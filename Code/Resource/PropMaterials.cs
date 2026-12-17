using FoxEngine.Formats;
using FoxEngine.Mounts;
using PackageInfo = FoxEngine.Formats.PackageInfo;

namespace FoxEngine.Resource;

/// <summary>
/// Materials for prop surfaces, made from the mount's own shader (Assets/shaders/fox.shader), which reads the game's
/// colour ("_bsm"), normal ("_nrm") and specular ("_srm") textures as they are stored. One material per distinct look,
/// shared by every model that uses it. A texture the game doesn't have, or that fails to load, is replaced by a neutral
/// stand-in (white, flat, mid-rough non-metal) so the surface still draws.
/// <para>
/// The mesh's render flags pick the shader's features: cut-out ("F_ALPHA_TEST"), alpha blended ("F_TRANSLUCENT"),
/// additive ("F_ADDITIVE"), two-sided ("F_RENDER_BACKFACES"), and unlit for the game's "constant" shaders.
/// </para>
/// </summary>
internal sealed class PropMaterials( FoxMount mount )
{
	const string Shader = "shaders/fox.shader";

	readonly Dictionary<string, Material> materials = new();
	readonly Dictionary<string, Texture> direct = new();
	static readonly Dictionary<string, Texture> flats = new();
	int made;

	public Material Get( PropSurface surface, PackageInfo package, List<string> problems )
	{
		var library = mount.Textures;
		var color = library.Find( surface.Color, package );
		var normal = library.Find( surface.Normal, package );
		var specular = library.Find( surface.Specular, package );
		if ( surface.Color is not null && color is null ) problems.Add( $"colour texture {Describe( surface.Color )} not found" );
		if ( surface.Normal is not null && normal is null ) problems.Add( $"normal map {Describe( surface.Normal )} not found" );
		if ( surface.Specular is not null && specular is null ) problems.Add( $"specular map {Describe( surface.Specular )} not found" );

		var key = $"{color?.Key}|{normal?.Key}|{specular?.Key}|{(int)surface.Blend}|{surface.TwoSided}|{surface.Unlit}";
		lock ( materials )
		{
			if ( materials.TryGetValue( key, out var cached ) ) return cached;
		}

		var material = Material.Create( $"foxengine/{mount.Ident}/material{System.Threading.Interlocked.Increment( ref made )}", Shader );
		material.SetFeature( "F_ALPHA_TEST", surface.Blend == PropBlend.AlphaTest ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", surface.Blend == PropBlend.Translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", surface.Blend == PropBlend.Additive ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", surface.TwoSided ? 1 : 0 );
		material.Set( "g_bUnlit", surface.Unlit );
		material.Set( "g_tColor", Load( color, problems ) ?? Texture.White );
		// x in alpha, y in green: 128 in both is a flat surface
		material.Set( "g_tNormal", Load( normal, problems ) ?? Flat( "normal", new Color32( 128, 128, 128, 128 ) ) );
		// No specular map: some shine, fairly rough, not metal
		material.Set( "g_tSpecular", Load( specular, problems ) ?? Flat( "specular", new Color32( 128, 170, 0, 255 ) ) );
		material.Set( "g_flNormalGreen", 1f );
		material.Set( "g_flAlphaTestReference", 0.5f );

		lock ( materials )
		{
			if ( materials.TryGetValue( key, out var raced ) ) return raced;
			materials[key] = material;
		}
		return material;
	}

	/// <summary>
	/// A texture through its registered resource (so models and the asset browser share one copy), or made here for
	/// textures that only exist inside a .pftxs bundle. Null when it can't be loaded (the reason goes into problems).
	/// </summary>
	Texture Load( FtexSource source, List<string> problems )
	{
		if ( source is null ) return null;
		if ( mount.TextureLoaderFor( source ) is { } loader )
		{
			var texture = Texture.Load( loader.Path );
			if ( texture is { IsValid: true, IsError: false } ) return texture;
			problems.Add( $"texture {loader.Path} failed to load" );
			return null;
		}

		lock ( direct )
		{
			if ( direct.TryGetValue( source.Key, out var cached ) ) return cached;
		}
		try
		{
			var texture = mount.CreateTexture( source );
			lock ( direct ) direct[source.Key] = texture;
			return texture;
		}
		catch ( Exception e )
		{
			problems.Add( $"texture {source} from {source.Origin} failed: {e.Message}" );
			return null;
		}
	}

	static string Describe( FmdlTexture texture ) => texture.FtexPath ?? ( texture.PathHash != 0 ? texture.PathHash.ToString( "x16" ) : texture.FileName );

	/// <summary>A one-pixel texture of one colour, shared.</summary>
	internal static Texture Flat( string name, Color32 colour )
	{
		lock ( flats )
		{
			if ( flats.TryGetValue( name, out var texture ) ) return texture;
			texture = Texture.Create( 1, 1 ).WithName( $"foxengine_{name}" ).WithData( new[] { colour } ).Finish();
			flats[name] = texture;
			return texture;
		}
	}

	public void Clear()
	{
		lock ( materials ) materials.Clear();
		lock ( direct ) direct.Clear();
	}
}
