using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	/// <summary>
	/// Names for the StrCode64 hashes in TPP models. Fox Engine's StrCode64 is the 48-bit "legacy" name hash
	/// (<see cref="Hashing.HashFileNameLegacy"/> of the text as is). Ground Zeroes models store the text itself; their
	/// names are hashed the same way so code can compare by hash in both games.
	/// <para>
	/// Built in are the identifiers the mount needs to build materials: texture roles ("Base_Tex_SRGB"), vector parameter
	/// roles ("URepeat_UV"), shader names ("fox_3ddf_basic") and techniques ("fox3DDF_Blin_LNM"). They come from
	/// kapuragu/mgsv-lookup-strings (fmdl/Dictionaries, commit c26cd1b; no licence: engine identifiers, kept as a list
	/// of names only). Bone, mesh group and material instance names need a dictionary file (<see cref="Load"/>), e.g.
	/// mgsv-lookup-strings' FmdlTool/fmdl_dictionary.txt.
	/// </para>
	/// </summary>
	public sealed class FmdlNames
	{
		readonly Dictionary<ulong, string> byHash = new Dictionary<ulong, string>();

		/// <summary>How many distinct names are known.</summary>
		public int Count => byHash.Count;

		/// <summary>StrCode64 of a name: the 48-bit legacy hash of the text (nothing stripped).</summary>
		public static ulong Hash( string text ) => Hashing.HashFileNameLegacy( text, false );

		/// <summary>A dictionary holding only the built-in material identifiers.</summary>
		public static FmdlNames CreateDefault()
		{
			var names = new FmdlNames();
			names.AddRange( TextureRoles );
			names.AddRange( ParameterRoles );
			names.AddRange( Shaders );
			names.AddRange( Techniques );
			return names;
		}

		public void Add( string name )
		{
			if ( string.IsNullOrEmpty( name ) ) return;
			byHash[Hash( name )] = name;
		}

		public void AddRange( IEnumerable<string> names )
		{
			foreach ( var name in names ) Add( name );
		}

		/// <summary>Adds every non-empty line of a dictionary (one name per line).</summary>
		public void Load( TextReader reader )
		{
			string line;
			while ( (line = reader.ReadLine()) != null )
			{
				line = line.Trim();
				if ( line.Length > 0 ) Add( line );
			}
		}

		public bool TryGet( ulong hash, out string name ) => byHash.TryGetValue( hash, out name );

		/// <summary>The name, or the hash in hex when unknown.</summary>
		public string NameOf( ulong hash ) => byHash.TryGetValue( hash, out var name ) ? name : hash.ToString( "x12" );

		/// <summary>Texture role names (material texture slots).</summary>
		public static readonly string[] TextureRoles =
		{
			"AnimMask_Tex_LIN", "Base_Tex_LIN", "Base_Tex_SRGB", "Base_Tex2_SRGB", "Burn_Tex_LIN", "BurningMap_Tex_SRGB",
			"BurnPattern_Tex_LIN", "CharcoalMap_Tex_SRGB", "CoverTranslucentMap_Tex_LIN", "CylindricalLayer_Tex_LIN",
			"Depth_Tex_LIN", "Dirty_Tex_LIN", "Distortion_Tex_LIN", "EdgeMask_Tex_LIN", "Fire_Tex_LIN",
			"GlassReflection_Tex_SRGB", "Gradient_Tex_LIN", "Height_Tex_LIN", "InternalNormalMap_Tex_NRM", "Layer_Tex_SRGB",
			"LayerMask_Tex_LIN", "LensHeight_Tex_LIN", "LightAdd_Tex_LIN", "Mask_Tex_LIN", "MatParamMap_Tex_LIN",
			"MetalicBacteria_Tex_LIN", "MetalicLayer_Tex_LIN", "Noise_Tex_LIN", "NormalMap_Tex_NRM", "RoughnessMap_Tex_LIN",
			"ScrollLayer_Tex_LIN", "ScrolMask_Tex_LIN", "SecondBase_Tex_SRGB", "Shift_Tex_LIN", "SmallSubNormalMap_Tex_NRM",
			"SpecularMap_Tex_LIN", "SpheremapReflection_Tex_LIN", "SubNormalMap_Tex_NRM", "SubNormalMask_Tex_LIN", "t_0",
			"t_1", "t_2", "t_3", "t_4", "t_5", "t_6", "t_7", "TensionSubNormalMap_Tex_NRM", "Translucent_Tex_LIN",
			"ViewReflection_Tex_LIN"
		};

		/// <summary>Vector parameter role names.</summary>
		public static readonly string[] ParameterRoles =
		{
			"Add_Roughness", "AlphaMax", "ambient", "AmbientLight", "AnglePow", "Anistropic_Diffusion",
			"Anistropic_MainLightDir", "BottomColor", "BurnColor", "BurningBlend", "BurnLayerIntensity", "ColorOffset",
			"CylinderCenter", "CylinderScale_U", "CylinderScale_V", "CylinderShiftAngle", "CylinderShiftAngleUp",
			"DBG_ViewPreblendReflection", "DBG_ViewSpecularOnly", "diffuse", "DirType", "DistortionAmount",
			"DistortionAmountDepthSampling", "DistortionAmountFireTexture", "DistortionVelocity", "Dummy0", "Dummy1",
			"EdgeRoughness", "EdgeTrans", "emission", "EndFadeDot", "FireLayerIntensity", "GlassColor", "GlassRoughness",
			"HairShiftScale", "HeightScale", "Incidence_Color", "Incidence_Roughness", "InnerMimeticRadiusMax",
			"InnerMimeticRadiusMin", "Lamp0Color", "Lamp0Dir", "Lamp0Intensity", "Lamp1Color", "Lamp1Dir", "Lamp1Intensity",
			"Lamp2Color", "Lamp2Dir", "Lamp2Intensity", "Light_Width0", "Light_Width1", "Light_Width2", "LightColor",
			"LightScale_0", "LightScale_1", "MaskColorAdd", "MatParamIndex_0", "MatParamIndex_1", "MatParamIndex_2",
			"MatParamIndex_3", "MimeticAlphaOffseet", "MimeticCenter", "MimeticRadiusMax", "MimeticRadiusMin",
			"MimeticRateAlphaRadiusMax", "MimeticRateAlphaRadiusMin", "MinRoughness", "NormalRotRate", "OldWindAmplitude",
			"OldWindAnimTime", "OldWindDir", "p0", "p1", "p2", "p3", "p4", "p5", "p6", "p7", "Radius", "ReflectionColor",
			"Rotate0", "Rotate1", "Rotate2", "Roughness_Value", "RoughnessFrequency", "SelfColor", "SelfColor2",
			"SelfColorBlend", "SelfColorIntensity", "SelfColorIntensityMax", "SelfColorIntensityMin", "ShadowColor",
			"SmallSubNormal_Blend", "Specular_Value", "StartFadeDot", "SubNormal_Blend", "TempolaryBaseColor",
			"TensionController", "TensionRate", "TensionShift", "Time", "ToneMap_Base", "ToneMap_Scale", "ToneMapExposureMax",
			"ToneMapExposureMin", "TopColor", "TppTonemap", "Translucent_Value", "transparency", "transparent",
			"TwincleOffsetX", "TwincleOffsetZ", "TwincleWeight", "Umax", "Umin", "URepeat_ScreenTex",
			"URepeat_SmallSubNorm_UV", "URepeat_SubNorm_UV", "URepeat_UV", "URepeatMetalic_UV", "URepeatMetalicAlpha_UV",
			"UShift_ScreenTex", "UShift_UV", "UShiftBL_UV", "ViewAttenuationIntensity", "ViewRangeMax", "ViewRangeMin",
			"Vmax", "Vmin", "VRepeat_ScreenTex", "VRepeat_SmallSubNorm_UV", "VRepeat_SubNorm_UV", "VRepeat_UV",
			"VRepeatMetalic_UV", "VRepeatMetalicAlpha_UV", "VShift_ScreenTex", "VShift_UV", "VShiftBL_UV", "WaterRoughness",
			"WaterTrans", "WeightDiffusion", "WeightDiffusionU", "WeightOffset", "WeightOffsetU", "WindAmplitude",
			"WindAnimRndOffset", "WindAnimTime", "WindDir", "WindOffset", "WindRandAmplitude"
		};

		/// <summary>Material (shader) names.</summary>
		public static readonly string[] Shaders =
		{
			"fox_3ddc_basic", "fox_3ddc_basic_nrmuv", "fox_3ddc_layer_nrmuv", "fox_3ddf_basic", "fox_3ddf_basic_multimt",
			"fox_3ddf_basic_multimt_dirty", "fox_3ddf_basic_multimt_nrmuv", "fox_3ddf_basic_nrmuv", "fox_3ddf_cloth",
			"fox_3ddf_cloth_dirty", "fox_3ddf_dirty", "fox_3ddf_dirty_uvscroll", "fox_3ddf_edge_trans", "fox_3ddf_eye",
			"fox_3ddf_fast_wave", "fox_3ddf_fast_wave_directivealpha", "fox_3ddf_fast_wave2", "fox_3ddf_hair",
			"fox_3ddf_incidence", "fox_3ddf_incidence_layer_multimt_dirty", "fox_3ddf_incidence_layer_multimt_tension_dirty",
			"fox_3ddf_incidence_nrmuv", "fox_3ddf_incidence_nrmuv_dirty", "fox_3ddf_layer", "fox_3ddf_layer_2subnorm",
			"fox_3ddf_layer_2subnorm_nrmuv", "fox_3ddf_layer_dirty", "fox_3ddf_layer_maskuv", "fox_3ddf_layer_maskuv_nrmuv",
			"fox_3ddf_layer_multimt", "fox_3ddf_layer_multimt_dirty", "fox_3ddf_layer_multimt_maskuv", "fox_3ddf_layer_nrmuv",
			"fox_3ddf_layer_subnorm", "fox_3ddf_layer_subnorm_dirty", "fox_3ddf_layer_subnorm_maskuv",
			"fox_3ddf_layer_subnorm_multimt_maskuv", "fox_3ddf_layer_subnorm_nrmuv", "fox_3ddf_lightcover",
			"fox_3ddf_micro_layer_subnorm_maskuv", "fox_3ddf_micro_roughness", "fox_3ddf_micro_roughness_nrmuv",
			"fox_3ddf_micro_roughness_subnorm", "fox_3ddf_normal_wave", "fox_3ddf_normal_wave_directivealpha",
			"fox_3ddf_reflector", "fox_3ddf_skin", "fox_3ddf_skin_dirty", "fox_3ddf_skin_layer_dirty",
			"fox_3ddf_skin_tension", "fox_3ddf_skin_tension_dirty", "fox_3ddf_subnorm", "fox_3ddf_subnorm_anim",
			"fox_3ddf_subnorm_anim_translucent", "fox_3ddf_subnorm_dirty", "fox_3ddf_subnorm_multimt",
			"fox_3ddf_subnorm_multimt_nrmuv", "fox_3ddf_subnorm_nrmmaskuv", "fox_3ddf_subnorm_nrmuv",
			"fox_3ddf_tempolary_albedoview", "fox_3ddf_tempolary_view", "fox_3ddf_translucent",
			"fox_3ddf_translucent_directivealpha", "fox_3dfw_constant", "fox_3dfw_constant_auto",
			"fox_3dfw_constant_gradation_ndr", "fox_3dfw_constant_ndr", "fox_3dfw_constant_srgb",
			"fox_3dfw_constant_srgb_auto", "fox_3dfw_glass", "fox_3dfw_glass_commonref", "fox_3dfw_lambert",
			"fox_3dfw_parallax_reflection", "fox_3dfw_water_cover", "fox_3dndw_shadow", "tpp_3ddc_rustdirty",
			"tpp_3ddc_rustdirty_nrmuv", "tpp_3ddf_bulletmark", "tpp_3ddf_burn_invisible",
			"tpp_3ddf_burn_invisible_trans_nrmuv", "tpp_3ddf_burn_vc", "tpp_3ddf_curtain_shadow_pictures",
			"tpp_3ddf_layer_rustdirty", "tpp_3ddf_lightcover_rustdirty", "tpp_3ddf_MetalicBacteria",
			"tpp_3ddf_MetalicBacteria_eye", "tpp_3ddf_MetalicBacteriaHair", "tpp_3ddf_rustdirty",
			"tpp_3ddf_rustdirty_multimt", "tpp_3dfw_constant_scroll", "tpp_3dfw_constant_sky",
			"tpp_3dfw_MetalicBacteria_glass", "tpp_3dfw_moon", "tpp_3dfw_PrimRiverModel", "tpp_3dfw_PrimRiverModelTwoLayer",
			"tpp_3dfw_star", "tpp_3dfw_targetmarker", "tpp_3dfw_VolginFire"
		};

		/// <summary>Shader technique names.</summary>
		public static readonly string[] Techniques =
		{
			"fox3DDC_Blin", "fox3DDC_Blin_LayerMul_NrmUV", "fox3DDC_Blin_LNM", "fox3DDC_Blin_NrmUV", "fox3DDC_Blin_NrmUV_LNM",
			"fox3DDF_Blin", "fox3DDF_Blin_2MT", "fox3DDF_Blin_2MT_Dirty", "fox3DDF_Blin_2MT_Dirty_LNM",
			"fox3DDF_Blin_2MT_LNM", "fox3DDF_Blin_2MT_NC", "fox3DDF_Blin_2MT_NC_LNM", "fox3DDF_Blin_2MT_NrmUV_LNM",
			"fox3DDF_Blin_3MT", "fox3DDF_Blin_3MT_Dirty_LNM", "fox3DDF_Blin_3MT_LNM", "fox3DDF_Blin_3MT_NC",
			"fox3DDF_Blin_3MT_NC_LNM", "fox3DDF_Blin_3MT_NrmUV_LNM", "fox3DDF_Blin_4MT", "fox3DDF_Blin_4MT_Dirty_LNM",
			"fox3DDF_Blin_4MT_LNM", "fox3DDF_Blin_Incidence_LayerBl_4MT_Dirty_LNM",
			"fox3DDF_Blin_Incidence_LayerBl_Tension_3MT_Dirty_LNM", "fox3DDF_Blin_Incidence_LayerMul_3MT_Dirty_LNM",
			"fox3DDF_Blin_Incidence_LayerMul_4MT_Dirty_LNM", "fox3DDF_Blin_Incidence_LayerMul_SubNorm_Dirty_LNM",
			"fox3DDF_Blin_Incidence_SubNorm_2MT_Dirty_LNM", "fox3DDF_Blin_Incidence_SubNorm_3MT_Dirty_LNM",
			"fox3DDF_Blin_Incidence_SubNorm_4MT_Dirty_LNM", "fox3DDF_Blin_LayerBl", "fox3DDF_Blin_LayerBl_2MT_Dirty_LNM",
			"fox3DDF_Blin_LayerBl_2MT_LNM", "fox3DDF_Blin_LayerBl_2MT_MaskUV_LNM", "fox3DDF_Blin_LayerBl_2SubNorm_LNM",
			"fox3DDF_Blin_LayerBl_2SubNorm_NrmUV_LNM", "fox3DDF_Blin_LayerBl_3MT", "fox3DDF_Blin_LayerBl_3MT_LNM",
			"fox3DDF_Blin_LayerBl_3MT_MaskUV_LNM", "fox3DDF_Blin_LayerBl_4MT_LNM", "fox3DDF_Blin_LayerBl_LNM",
			"fox3DDF_Blin_LayerBl_MaskUV", "fox3DDF_Blin_LayerBl_MaskUV_LNM", "fox3DDF_Blin_LayerBl_MaskUV_NrmUV_LNM",
			"fox3DDF_Blin_LayerBl_SubNorm_MaskUV", "fox3DDF_Blin_LayerBl_SubNorm_MaskUV_LNM",
			"fox3DDF_Blin_LayerBl_SubNorm_NrmLyMskUV", "fox3DDF_Blin_LayerBl_SubNorm_NrmLyMskUV_LNM",
			"fox3DDF_Blin_LayerMul_2MT_Dirty_LNM", "fox3DDF_Blin_LayerMul_2MT_LNM", "fox3DDF_Blin_LayerMul_2SubNorm_LNM",
			"fox3DDF_Blin_LayerMul_2SubNorm_NrmUV_LNM", "fox3DDF_Blin_LayerMul_3MT", "fox3DDF_Blin_LayerMul_3MT_LNM",
			"fox3DDF_Blin_LayerMul_4MT", "fox3DDF_Blin_LayerMul_4MT_LNM", "fox3DDF_Blin_LayerMul_Dirty_LNM",
			"fox3DDF_Blin_LayerMul_LNM", "fox3DDF_Blin_LayerMul_SubNorm_Dirty_LNM", "fox3DDF_Blin_LayerMul_SubNorm_LNM",
			"fox3DDF_Blin_LayerMul_SubNorm_NrmUV_LNM", "fox3DDF_Blin_LayerSRGBBl", "fox3DDF_Blin_LayerSRGBBl_2SubNorm_LNM",
			"fox3DDF_Blin_LayerSRGBBl_2SubNorm_NrmUV", "fox3DDF_Blin_LayerSRGBBl_2SubNorm_NrmUV_LNM",
			"fox3DDF_Blin_LayerSRGBBl_LNM", "fox3DDF_Blin_LayerSRGBBl_MaskUV", "fox3DDF_Blin_LayerSRGBBl_MaskUV_LNM",
			"fox3DDF_Blin_LayerSRGBBl_MaskUV_NrmUV_LNM", "fox3DDF_Blin_LayerSRGBBl_SubNorm_2MT_MaskUV_LNM",
			"fox3DDF_Blin_LayerSRGBBl_SubNorm_LNM", "fox3DDF_Blin_LayerSRGBBl_SubNorm_MaskUV",
			"fox3DDF_Blin_LayerSRGBBl_SubNorm_MaskUV_LNM", "fox3DDF_Blin_LayerSRGBBl_SubNorm_NrmLyMskUV_LNM",
			"fox3DDF_Blin_LNM", "fox3DDF_Blin_MicroRoughness_LayerSRGBBl_SubNorm_MaskUV",
			"fox3DDF_Blin_MicroRoughness_SubNorm_LNM", "fox3DDF_Blin_NC", "fox3DDF_Blin_NC_LNM", "fox3DDF_Blin_NrmUV",
			"fox3DDF_Blin_NrmUV_LNM", "fox3DDF_Blin_NrmUV_NC_LNM", "fox3DDF_Blin_SubNorm", "fox3DDF_Blin_SubNorm_2MT",
			"fox3DDF_Blin_SubNorm_2MT_LNM", "fox3DDF_Blin_SubNorm_2MT_NrmUV_LNM", "fox3DDF_Blin_SubNorm_3MT",
			"fox3DDF_Blin_SubNorm_3MT_LNM", "fox3DDF_Blin_SubNorm_4MT_LNM", "fox3DDF_Blin_SubNorm_Dirty_LNM",
			"fox3DDF_Blin_SubNorm_LNM", "fox3DDF_Blin_SubNorm_NC", "fox3DDF_Blin_SubNorm_NC_LNM",
			"fox3DDF_Blin_SubNorm_NrmMaskUV_LNM", "fox3DDF_Blin_SubNorm_NrmUV", "fox3DDF_Blin_SubNorm_NrmUV_LNM",
			"fox3DDF_Blin_SubNorm_NrmUV_NC_LNM", "fox3DDF_Blin_SubNormAnim", "fox3DDF_Blin_SubNormAnim_LNM",
			"fox3DDF_Blin_SubNormAnim_NC_LNM", "fox3DDF_Blin_SubNormAnim_Translucent_LNM",
			"fox3DDF_Blin_SubNormAnim_Translucent_NC_LNM", "fox3DDF_Blin_Translucent",
			"fox3DDF_Blin_Translucent_DirectiveAlpha_NC_LNM", "fox3DDF_Blin_Translucent_LNM", "fox3DDF_Blin_Translucent_NC",
			"fox3DDF_Blin_Translucent_NC_LNM", "fox3DDF_Cloth", "fox3DDF_Cloth_Dirty_LNM", "fox3DDF_Cloth_LNM",
			"fox3DDF_Cloth_NC_Dirty_LNM", "fox3DDF_Cloth_NC_LNM", "fox3DDF_Dirty", "fox3DDF_Dirty_LNM",
			"fox3DDF_Dirty_UVSCroll_LNM", "fox3DDF_EdgeTrans_LNM", "fox3DDF_Eye", "fox3DDF_Eye_LNM",
			"fox3DDF_FastLeaf_DirectiveAlpha", "fox3DDF_FastLeafNormal_DirectiveAlpha_LNM", "fox3DDF_FastWave",
			"fox3DDF_FastWave_DirectiveAlpha", "fox3DDF_FastWave2", "fox3DDF_Hair", "fox3DDF_Hair_NC",
			"fox3DDF_Incidence_LNM", "fox3DDF_Incidence_NrmUV_Dirty", "fox3DDF_Incidence_NrmUV_Dirty_LNM",
			"fox3DDF_Incidence_NrmUV_LNM", "fox3DDF_LightCover_LNM", "fox3DDF_MicroRoughness", "fox3DDF_MicroRoughness_LNM",
			"fox3DDF_MicroRoughness_NrmUV_LNM", "fox3DDF_NormalWave", "fox3DDF_NormalWave_DirectiveAlpha_LNM",
			"fox3DDF_NormalWave_LNM", "fox3DDF_Reflector_LNM", "fox3DDF_Skin", "fox3DDF_Skin_Dirty", "fox3DDF_Skin_Dirty_LNM",
			"fox3DDF_Skin_LayerMul_Dirty_LNM", "fox3DDF_Skin_LayerMul_NrmUV_Dirty_LNM", "fox3DDF_Skin_LNM",
			"fox3DDF_Skin_Tension", "fox3DDF_Skin_Tension_Dirty", "fox3DDF_Skin_Tension_Dirty_LNM",
			"fox3DDF_Skin_Tension_LNM", "fox3DDF_TempolaryAlbedoView", "fox3DDF_TempolaryView", "fox3DFW_Constant",
			"fox3DFW_Constant_Auto", "fox3DFW_Constant_Auto_Add", "fox3DFW_Constant_Gradation_NDR", "fox3DFW_Constant_NDR",
			"fox3DFW_Constant_NDR_Add", "fox3DFW_ConstantSRGB", "fox3DFW_ConstantSRGB_Add", "fox3DFW_ConstantSRGB_Auto",
			"fox3DFW_ConstantSRGB_Auto_Add", "fox3DFW_Glass", "fox3DFW_Glass_CommonRef", "fox3DFW_Glass_CommonRef_LNM",
			"fox3DFW_Glass_LNM", "fox3DFW_GlassColor_CommonRef", "fox3DFW_GlassColor_CommonRef_LNM", "fox3DFW_GlassColor_LNM",
			"fox3DFW_Lambert_LNM", "fox3DFW_ParallaxReflection", "fox3DFW_WaterCover_LNM", "fox3DNDW_Shadow",
			"tpp3DDC_MetalicBacteria_DirtyNrmUV_LNM", "tpp3DDC_RustDirty_LNM", "tpp3DDC_RustDirty_NrmUV_LNM",
			"tpp3DDF_Blin_LayerMul_RustDirty_LNM", "tpp3DDF_BulletMark_LNM", "tpp3DDF_Burn_VC_LNM",
			"tpp3DDF_BurnInvisible_LayerSRGBBl_Dirty_NrmUV_LNM", "tpp3DDF_BurnInvisible_NC_LNM",
			"tpp3DDF_BurnInvisible_Translucent_NC_LNM", "tpp3DDF_BurnInvisible_Translucent_NrmUV_NC_LNM",
			"tpp3DDF_CurtainShadowPictures_NC_LNM", "tpp3DDF_LightCover_RustDirty_LNM", "tpp3DDF_MetalicBacteria",
			"tpp3DDF_MetalicBacteria_Eye_LNM", "tpp3DDF_MetalicBacteria_LNM", "tpp3DDF_MetalicBacteriaHair",
			"tpp3DDF_MetalicBacteriaInnerNormal_LNM", "tpp3DDF_MetalicBacteriaLayerMulSubnormalDirty_LNM",
			"tpp3DDF_MetalicBacteriaNoColor_2MT_LNM", "tpp3DDF_MetalicBacteriaNoColor_4MT_LNM",
			"tpp3DDF_MetalicBacteriaSubnormalDirty_LNM", "tpp3DDF_RustDirty_2MT_LNM", "tpp3DDF_RustDirty_LNM",
			"tpp3DDF_RustDirty_UVSCroll_LNM", "tpp3DFW_Constant_Scroll", "tpp3DFW_Constant_Sky", "tpp3DFW_GenerativeClouds",
			"tpp3DFW_MetalicBacteriaGlass_CommonRef_LNM", "tpp3DFW_Moon", "tpp3DFW_PrimRiverModel",
			"tpp3DFW_PrimRiverModel_LNM", "tpp3DFW_PrimRiverModelTwoLayer", "tpp3DFW_PrimRiverModelTwoLayer_LNM",
			"tpp3DFW_Star", "tpp3DFW_StaticSky", "tpp3DFW_TargetMarker", "tpp3DFW_VolginFire"
		};
	}
}
