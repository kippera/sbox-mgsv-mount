using FoxEngine.Formats;
using FoxEngine.Mounts;
using PackageInfo = FoxEngine.Formats.PackageInfo;

namespace FoxEngine.Resource;

/// <summary>A level's rain, for its materials: where the sky is open. The picture is filled in once the level is built.</summary>
internal sealed class RainOnMap( Texture roofs, Vector4 area )
{
	public void Set( Material material )
	{
		material.Set( "g_bWet", true );
		material.Set( "g_tRoofs", roofs );
		material.Set( "g_vRoofArea", area );
	}
}

/// <summary>
/// Materials for prop surfaces, made from the mount's own shader (Assets/shaders/fox.shader), which reads the game's
/// colour ("_bsm"), normal ("_nrm") and specular ("_srm") textures as they are stored. One material per distinct look,
/// shared by every model that uses it. A texture the game doesn't have, or that fails to load, is replaced by a neutral
/// stand-in (white, flat, mid-rough non-metal) so the surface still draws.
/// <para>
/// The mesh's render flags pick the shader's features: cut-out ("F_ALPHA_TEST"), alpha blended ("F_TRANSLUCENT"),
/// additive ("F_ADDITIVE"), two-sided ("F_RENDER_BACKFACES"), and unlit for the game's "constant" shaders.
/// </para>
/// <para>
/// Layered materials ("F_LAYERED") also get the paint layer, its mask and the layer's UV transform; see
/// <see cref="PropSurface"/>. A material with a layer but no mask slot takes the layer everywhere (D-Dog's and the
/// prisoners' skin techniques have none); a layer or mask the game lacks, or one meant for the second UV set, which
/// the mount doesn't stream yet, leaves the base colour as it is.
/// </para>
/// </summary>
internal sealed class PropMaterials( FoxMount mount )
{
	const string Shader = "shaders/fox.shader";

	readonly Dictionary<string, Material> materials = new();
	readonly System.Runtime.CompilerServices.ConditionalWeakTable<RainOnMap, Dictionary<string, Material>> ofRain = new();
	readonly Dictionary<string, Texture> direct = new();
	static readonly Dictionary<string, Texture> flats = new();
	int made;

	public Material Get( PropSurface surface, PackageInfo package, List<string> problems, RainOnMap rain = null, Vector4 sway = default )
	{
		var library = mount.Textures;
		var color = surface.Override( "Base_Tex_SRGB" ) ?? library.Find( surface.Color, package );
		var normal = surface.Override( "NormalMap_Tex_NRM" ) ?? library.Find( surface.Normal, package );
		var specular = surface.Override( "SpecularMap_Tex_LIN" ) ?? library.Find( surface.Specular, package );
		if ( surface.Color is not null && color is null ) problems.Add( $"colour texture {Describe( surface.Color )} not found" );
		if ( surface.Normal is not null && normal is null ) problems.Add( $"normal map {Describe( surface.Normal )} not found" );
		if ( surface.Specular is not null && specular is null ) problems.Add( $"specular map {Describe( surface.Specular )} not found" );

		// The layer: off unless its colour is found and the mask (when the material has one) is too
		FtexSource layer = null, layerMask = null;
		bool layered = surface.LayerMode != PropLayerMode.None && surface.Layer is not null;
		if ( layered )
		{
			layer = surface.Override( "Layer_Tex_SRGB" ) ?? library.Find( surface.Layer, package );
			layerMask = surface.Override( "LayerMask_Tex_LIN" ) ?? library.Find( surface.LayerMask, package );
			if ( layer is null ) problems.Add( $"layer texture {Describe( surface.Layer )} not found" );
			if ( surface.LayerMask is not null && layerMask is null ) problems.Add( $"layer mask {Describe( surface.LayerMask )} not found" );
			layered = layer is not null && ( surface.LayerMask is null || layerMask is not null );
		}
		// An eye: the iris over the eyeball's placeholder disc, where the cornea's height map is (see PropSurface.Eye)
		FtexSource iris = null, lens = null;
		if ( surface.Eye )
		{
			iris = surface.Override( "Base_Tex2_SRGB" ) ?? library.Find( surface.Iris, package );
			lens = surface.Override( "LensHeight_Tex_LIN" ) ?? library.Find( surface.Lens, package );
			if ( iris is null || lens is null ) iris = lens = null;
		}
		var uv = surface.LayerUv;
		var layerKey = layered ? $"{layer.Key}|{layerMask?.Key}|{(int)surface.LayerMode}|{uv.X}|{uv.Y}|{uv.Z}|{uv.W}|{surface.LayerOnSecondUv}|{surface.MaskOnSecondUv}" : "";

		var key = $"{color?.Key}|{normal?.Key}|{specular?.Key}|{(int)surface.Blend}|{surface.TwoSided}|{surface.Unlit}|{surface.Emissive}|{surface.SelfColor}|{layerKey}|{surface.Eye}|{iris?.Key}|{lens?.Key}|{sway}";
		// A level's own stay with the level: its loader holds what draws with them
		var materials = rain is null ? this.materials : ofRain.GetOrCreateValue( rain );
		lock ( materials )
		{
			if ( materials.TryGetValue( key, out var cached ) ) return cached;
		}

		var material = Material.Create( $"foxengine/{mount.Ident}/material{System.Threading.Interlocked.Increment( ref made )}", Shader );
		material.SetFeature( "F_ALPHA_TEST", surface.Blend == PropBlend.AlphaTest ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", surface.Blend == PropBlend.Translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", surface.Blend == PropBlend.Additive ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", surface.TwoSided ? 1 : 0 );
		material.SetFeature( "F_LAYERED", layered ? 1 : 0 );
		// The mesh streams its second uv set for these (PropBatch / CharacterBatch Uvs2)
		material.SetFeature( "F_SECONDARY_UV", layered && surface.LayerNeedsSecondUv ? 1 : 0 );
		material.SetFeature( "F_SWAY", sway != default ? 1 : 0 );
		material.Set( "g_vSwayShape", sway );
		material.Set( "g_bLayerOnUv2", layered && surface.LayerOnSecondUv );
		material.Set( "g_bMaskOnUv2", layered && surface.MaskOnSecondUv );
		material.Set( "g_bUnlit", surface.Unlit );
		material.Set( "g_bEmissive", surface.Emissive );
		material.Set( "g_vSelfColor", new Vector4( surface.SelfColor.X, surface.SelfColor.Y, surface.SelfColor.Z, surface.SelfColor.W ) );
		material.Set( "g_tColor", Load( color, problems ) ?? Texture.White );
		// x in alpha, y in green: 128 in both is a flat surface
		material.Set( "g_tNormal", Load( normal, problems ) ?? Flat( "normal", new Color32( 128, 128, 128, 128 ) ) );
		// No specular map: some shine, fairly rough, not metal
		material.Set( "g_tSpecular", Load( specular, problems ) ?? Flat( "specular", new Color32( 128, 170, 0, 255 ) ) );
		// No layer: white over a black mask leaves the base as it is in either mode
		var layerTexture = layered ? Load( layer, problems ) : null;
		var maskTexture = layered && layerMask is not null ? Load( layerMask, problems ) : null;
		if ( layered && ( layerTexture is null || ( layerMask is not null && maskTexture is null ) ) ) layerTexture = maskTexture = null;
		material.Set( "g_tLayer", layerTexture ?? Texture.White );
		material.Set( "g_tLayerMask", maskTexture ?? ( layerTexture is not null ? Texture.White : Flat( "black", new Color32( 0, 0, 0, 255 ) ) ) );
		material.Set( "g_vLayerUv", new Vector4( uv.X, uv.Y, uv.Z, uv.W ) );
		material.Set( "g_flLayerBlend", surface.LayerMode == PropLayerMode.Blend ? 1f : 0f );
		material.Set( "g_bEye", surface.Eye );
		material.Set( "g_bHasIris", iris is not null );
		material.Set( "g_tIris", ( iris is not null ? Load( iris, problems ) : null ) ?? Texture.White );
		material.Set( "g_tLensHeight", ( lens is not null ? Load( lens, problems ) : null ) ?? Flat( "black", new Color32( 0, 0, 0, 255 ) ) );
		material.Set( "g_flIrisScale", PropSurface.IrisScale );
		material.Set( "g_flNormalGreen", 1f );
		material.Set( "g_flAlphaTestReference", 0.5f );
		if ( rain is null ) material.Set( "g_bWet", false );
		else rain.Set( material );

		lock ( materials )
		{
			if ( materials.TryGetValue( key, out var raced ) ) return raced;
			materials[key] = material;
		}
		return material;
	}

	/// <summary>
	/// The material of a decal or a road. One of its own every time: those made earlier are drawn earlier, so a level asks
	/// for them in the order they lie on each other.
	/// </summary>
	public Material Decal( FtexSource color, FtexSource normal, FtexSource specular, List<string> problems, RainOnMap rain )
	{
		var material = Material.Create( $"foxengine/{mount.Ident}/decal{System.Threading.Interlocked.Increment( ref made ):d6}", "shaders/fox_decal.shader" );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		material.Set( "g_tColor", Load( color, problems ) ?? Texture.Transparent );
		material.Set( "g_tNormal", Load( normal, problems ) ?? Flat( "normal", new Color32( 128, 128, 128, 128 ) ) );
		material.Set( "g_tSpecular", Load( specular, problems ) ?? Flat( "specular", new Color32( 128, 170, 0, 255 ) ) );
		if ( rain is null ) material.Set( "g_bWet", false );
		else rain.Set( material );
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
