using FoxEngine.Formats;
using FoxEngine.Resource;
using PackageInfo = FoxEngine.Formats.PackageInfo;

namespace FoxEngine.Mounts;

/// <summary>
/// What both Metal Gear Solid V mounts share once their files are indexed: registering every model and texture as an
/// s&amp;box resource, and the textures and materials those models are drawn with. A game file "/Assets/tpp/x/y.fmdl"
/// becomes <c>mount://&lt;ident&gt;/Assets/tpp/x/y.vmdl</c>, an .ftex <c>mount://&lt;ident&gt;/Assets/.../name.vtex</c>
/// (see <see cref="PropCatalog"/>).
/// </summary>
public abstract class FoxMount : BaseGameMount
{
	/// <summary>Textures are loaded at most this many pixels across (the games go up to 8192), to keep video memory sane.</summary>
	internal const int MaxTextureSize = 2048;

	/// <summary>Every file the mount can see, by archive hash and (when the dictionary knows it) by path.</summary>
	internal FileIndex Files { get; private protected set; }

	/// <summary>Every file inside every package, by inner path and by type.</summary>
	internal PackageIndex Packages { get; private protected set; }

	/// <summary>Finds the textures models refer to (archives, packages, the .pftxs next to a model's package).</summary>
	internal TextureLibrary Textures { get; private set; }

	/// <summary>The game's form variations, used to dress props the way the game does by default (null when unused).</summary>
	internal FormVariationLibrary Variations { get; private set; }

	/// <summary>
	/// Whether props get their default form variation's textures. TPP needs it (animal coats and weapon paint are
	/// white placeholders without it); GZ's variation paths are scrambled and no GZ model needs one.
	/// </summary>
	protected virtual bool UsesFormVariations => false;

	/// <summary>The material and texture role names models are read with (Phantom Pain stores only their hashes).</summary>
	internal static FmdlNames ModelNames => modelNames.Value;
	static readonly Lazy<FmdlNames> modelNames = new( FmdlNames.CreateDefault );

	/// <summary>Short name for log lines, e.g. "MGSV TPP mount".</summary>
	internal abstract string LogName { get; }

	readonly Dictionary<string, FtexLoader> textureLoaders = new();
	readonly PropMaterials materials;

	protected FoxMount()
	{
		materials = new PropMaterials( this );
	}

	/// <summary>
	/// Registers every model in the packages and every named texture, once <see cref="Files"/> and <see cref="Packages"/>
	/// are set. Textures are helpers (hidden from the asset browser); models are listed on the spawn menu's Props page
	/// under the game, by folder, except the obvious non-props <see cref="PropCatalog.IsHidden"/> picks out.
	/// </summary>
	protected void RegisterResources( MountContext context )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		Textures = new TextureLibrary( Files, Packages );
		Variations = UsesFormVariations ? new FormVariationLibrary( Files, Packages ) : null;
		if ( Variations is { } variations )
		{
			// Parsing every variation takes about a second; start now so the first prop doesn't wait (nothing waits on this)
			_ = GameTask.RunInThreadAsync( () =>
			{
				try { variations.EnsureLoaded(); }
				catch ( Exception e ) { Log.Warning( e, $"{LogName}: couldn't read the form variations" ); }
			} );
		}
		var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		// Textures in the archives, then the few inside packages; first copy of a path wins
		int textures = 0;
		foreach ( var file in Files.InPriorityOrder )
		{
			if ( file.Entry.Extension != "ftex" || file.Entry.Name is null ) continue;
			if ( AddTexture( context, TextureLibrary.FromArchive( file ), file.Entry.Name, taken ) ) textures++;
		}
		foreach ( var file in Packages.WithExtension( "ftex" ) )
			if ( file.Named && AddTexture( context, TextureLibrary.FromPackage( file ), file.Path, taken ) ) textures++;

		// Models: the package index already keeps only the first copy of each path (copies of a model never differ)
		int models = 0, hidden = 0;
		foreach ( var file in Packages.WithExtension( "fmdl" ) )
		{
			var path = PropCatalog.ResourcePath( file.Path, file.Named );
			if ( !taken.Add( path + ".vmdl" ) ) continue;
			bool hide = PropCatalog.IsHidden( file.Path, file.Named );
			if ( hide ) hidden++;
			context.Add( ResourceType.Model, path, new PropLoader( file ) { Flags = hide ? ResourceFlags.DeveloperOnly : default } );
			models++;
		}

		Log.Info( $"{LogName}: registered {models} models ({hidden} hidden from the spawn menu) and {textures} textures in {timer.ElapsedMilliseconds} ms" );
	}

	bool AddTexture( MountContext context, FtexSource source, string gamePath, HashSet<string> taken )
	{
		var path = PropCatalog.ResourcePath( gamePath );
		if ( !taken.Add( path + ".vtex" ) ) return false;
		var loader = new FtexLoader( source ) { Flags = ResourceFlags.DeveloperOnly };
		context.Add( ResourceType.Texture, path, loader );
		lock ( textureLoaders ) textureLoaders.TryAdd( source.Key, loader );
		return true;
	}

	/// <summary>The registered texture resource for a texture, or null when it isn't one (textures only found in a .pftxs).</summary>
	internal FtexLoader TextureLoaderFor( FtexSource source )
	{
		lock ( textureLoaders )
			return textureLoaders.TryGetValue( source.Key, out var loader ) ? loader : null;
	}

	/// <summary>The material a prop surface is drawn with (shared by every model that draws the same way).</summary>
	internal Material GetMaterial( PropSurface surface, PackageInfo package, List<string> problems ) => materials.Get( surface, package, problems );

	/// <summary>
	/// Converts a texture to an engine texture (largest levels above <see cref="MaxTextureSize"/> left out). Null for cube
	/// maps and volume textures, which props don't use. Throws on damaged data.
	/// </summary>
	internal Texture CreateTexture( FtexSource source )
	{
		var dds = Textures.ToDds( source, MaxTextureSize, out _ );
		return dds is null ? null : Sandbox.Mounting.TextureLoader.FromDds( dds );
	}

	/// <summary>Forgets every registered loader, texture and material (the engine drops the resources themselves).</summary>
	protected void ClearResources()
	{
		lock ( textureLoaders ) textureLoaders.Clear();
		materials.Clear();
		Textures = null;
		Variations = null;
	}
}
