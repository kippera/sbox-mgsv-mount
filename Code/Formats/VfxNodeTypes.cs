using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>What a node of an effect graph does, from the end of its class name.</summary>
	public enum VfxNodeRole
	{
		/// <summary>FxModuleGraph: the effect itself; its inputs are the shapes and program effects.</summary>
		Graph,
		/// <summary>...ShapeNode: what is drawn (sprites, planes, lights, models, trails ...).</summary>
		Shape,
		/// <summary>...EmitNode: when and how many particles a shape gives off.</summary>
		Emit,
		/// <summary>...LifeNode: how long each particle lives.</summary>
		Life,
		/// <summary>...VectorNode: a value (position, size, colour, rotation, UV) worked out per particle.</summary>
		Vector,
		/// <summary>...MaterialNode: the texture and how it is blended.</summary>
		Material,
		/// <summary>...ProgramEffectNode: something done rather than drawn (a sound, a camera shake ...).</summary>
		Program,
		/// <summary>A class whose name isn't known (only its hash is).</summary>
		Unknown,
	}

	/// <summary>One node class: its name hash, name and property layout.</summary>
	public sealed class VfxNodeType
	{
		/// <summary>The low 48 bits of the class name's StrCode64, as stored in the file.</summary>
		public ulong Hash;

		/// <summary>The class name ("FxSpriteRotShapeNode"); "Unnamed_&lt;hash&gt;" when only the hash is known.</summary>
		public string Name;

		/// <summary>Each property's element size in bytes (1, 2, 4, 8, 12 or 16), or 0 for a string.</summary>
		public int[] Layout;

		public VfxNodeRole Role;

		/// <summary>
		/// The properties a version 0 file (Ground Zeroes') stores, in its order: index in <see cref="Layout"/> and element
		/// size there. Null when it stores them all as <see cref="Layout"/> says.
		/// </summary>
		public (int Property, int Size)[] Older;

		public override string ToString() => Name;
	}

	/// <summary>
	/// The node classes found in the games' .vfx files and their property layouts. The
	/// files store no layout and no property names: each property is a count byte followed by that many values of a fixed
	/// size per class. The sizes below were worked out from the data alone (every file of both games parses to its end
	/// with them, see docs/SURVIVE_EFFECTS.md); the names are the classes' own, found by matching their StrCode64 hashes.
	/// </summary>
	public static class VfxNodeTypes
	{
		static readonly Dictionary<ulong, VfxNodeType> byHash = new Dictionary<ulong, VfxNodeType>();
		static readonly Dictionary<string, VfxNodeType> byName = new Dictionary<string, VfxNodeType>( StringComparer.Ordinal );

		/// <summary>Every known class.</summary>
		public static IEnumerable<VfxNodeType> All => byHash.Values;

		/// <summary>The class with this hash, or null.</summary>
		public static VfxNodeType Find( ulong hash ) => byHash.TryGetValue( hash, out var type ) ? type : null;

		/// <summary>The class with this name, or null.</summary>
		public static VfxNodeType Find( string name ) => byName.TryGetValue( name, out var type ) ? type : null;

		static VfxNodeRole RoleOf( string name )
		{
			if ( name == "FxModuleGraph" ) return VfxNodeRole.Graph;
			if ( name.StartsWith( "Unnamed_", StringComparison.Ordinal ) ) return VfxNodeRole.Unknown;
			if ( name.EndsWith( "ShapeNode", StringComparison.Ordinal ) ) return VfxNodeRole.Shape;
			if ( name.EndsWith( "EmitNode", StringComparison.Ordinal ) ) return VfxNodeRole.Emit;
			if ( name.EndsWith( "LifeNode", StringComparison.Ordinal ) ) return VfxNodeRole.Life;
			if ( name.EndsWith( "MaterialNode", StringComparison.Ordinal ) || name.EndsWith( "Material2Node", StringComparison.Ordinal ) ) return VfxNodeRole.Material;
			if ( name.EndsWith( "ProgramEffectNode", StringComparison.Ordinal ) ) return VfxNodeRole.Program;
			return VfxNodeRole.Vector;
		}

		static VfxNodeTypes()
		{
			foreach ( var (hash, name, layout) in Table )
			{
				var parts = layout.Length == 0 ? Array.Empty<string>() : layout.Split( ',' );
				var sizes = new int[parts.Length];
				for ( int i = 0; i < parts.Length; i++ ) sizes[i] = parts[i] == "s" ? 0 : int.Parse( parts[i] );
				var type = new VfxNodeType { Hash = hash, Name = name, Layout = sizes, Role = RoleOf( name ) };
				byHash[hash] = type;
				byName[name] = type;
			}
			foreach ( var (name, order) in OlderTable )
			{
				var type = byName[name];
				var older = new List<(int, int)>();
				if ( order.StartsWith( "-", StringComparison.Ordinal ) )
				{
					var missing = Array.ConvertAll( order.Substring( 1 ).Split( ',' ), int.Parse );
					for ( int i = 0; i < type.Layout.Length; i++ )
						if ( Array.IndexOf( missing, i ) < 0 ) older.Add( (i, type.Layout[i]) );
				}
				else
					foreach ( var part in order.Split( ',' ) )
					{
						var pair = part.Split( ':' );
						int property = int.Parse( pair[0] );
						older.Add( (property, pair.Length > 1 ? int.Parse( pair[1] ) : type.Layout[property]) );
					}
				type.Older = older.ToArray();
			}
		}

		/// <summary>
		/// How version 0 files (all of Ground Zeroes') differ: "-6" lacks property 6; "1,2,0:1" stores 1, 2 and 0 in that
		/// order, 0 as one byte. Worked out by lining up the 279 effects both games have; where neighbours of one size are
		/// always equal, which of them is missing is a guess. FxBulletLineProgramEffectNode differs too (5 effects, not worked out).
		/// </summary>
		static readonly (string, string)[] OlderTable =
		{
			( "FxModuleGraph", "-6" ),
			( "FxInfinityLifeNode", "-0" ),
			( "FxIntervalProbabilityEmitNode", "-2" ),
			( "FxNumLodEmitNode", "-6" ),
			( "FxCompositionVectorNode", "1,2,3,4,0" ),
			( "FxDragTimeVectorNode", "0,1:1,2" ),
			( "FxUVAnimeIntervalVectorNode", "-4,5" ),
			( "FxPoolVectorNode", "-1" ),
			( "FxReceiveVectorNode", "-8" ),
			( "FxSpotLightShapeNode", "-6,10" ),
			( "FxSoundCallProgramEffectNode", "-0,7,9" ),
			( "TppCameraShakeProgramEffectNode", "-3" ),
			( "TppLensFlareProgramEffectNode", "-2" ),
			( "TppLightProbeProgramEffectNode", "-1,2,9" ),
			( "Unnamed_f4f176d36f96", "-1" ),
			( "Unnamed_240246d32803", "1,2,3,4,0" ),
			( "FxScrollAnimationMaterialNode", "-6,7,8,9,11,12" ),
			( "TppLiquidMaterial2Node", "-4,6,7,11,13,14,17,18,19,20,22" ),
		};

		// (hash, name, element sizes with "s" for a string)
		static readonly (ulong, string, string)[] Table =
		{
			( 0xc5ce8b05d065, "FxAddPoolVectorNode", "4,4,4,4,s" ),
			( 0xef6ffbda7364, "FxBulletLineProgramEffectNode", "4,4,4,4,4,4,4,4,4,4,4,16,4,4,4,4,4,4,4,1,1,1,1,1,4,4,4,4,4,1,4,4,16,4,4,4,8,4,4,4,4,4,4,1,1,4,4,16,4,4,4,4,1,4,4,4,4,4,4,4,4,1,s,4,4,4,4" ),
			( 0xfcd82bb07018, "FxCameraAngleVectorNode", "4,1" ),
			( 0x08c15443a663, "FxCameraCorrectionMaterialNode", "4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,s" ),
			( 0xd94ae32798ab, "FxCameraCorrectionVectorNode", "4,4,4,1,4,4,4,4,4" ),
			( 0x07e770795051, "FxCameraFollowVectorNode", "16,1,1" ),
			( 0xcf85dbda6620, "FxCloneShapeNode", "16,4,1,1,1,16,16,8,4" ),
			( 0x9d7c0f2a4e3c, "FxColorVectorNode", "16" ),
			( 0xc7a9f99df5f2, "FxCompositionVectorNode", "4,1,1,1,1" ),
			( 0x37388fadd256, "FxConstLifeNode", "4" ),
			( 0xc5011e050127, "FxConstScaleVectorNode", "1,1,1,1,4" ),
			( 0x3ee12d07f4da, "FxConstVectorNode", "4,1,16,4" ),
			( 0xa2698b6acf34, "FxConstantMaterialNode", "4,4,4,4,4,4,4,4,4,1,4,4,4,4,4,4,4,s,4,4,4,4,4,4,1,1,s" ),
			( 0xfb8ebdf6f89b, "FxDecalShapeNode", "16,4,4,1,1,2,4,1,16,16,4,8,4,s,4,4,4,4,1,16,4,8,s,1" ),
			( 0xd91e15e2d2c8, "FxDelayNumEmitNode", "4,4,4,4,4,4" ),
			( 0x7d6eb4118a12, "FxDistanceEmitVectorNode", "4" ),
			( 0x2403d433376e, "FxDistanceNumEmitNode", "4,4" ),
			( 0xc43bc7d3fa9a, "FxDistortionMaterialNode", "4,4,1,4,s" ),
			( 0x3905e060b8c7, "FxDragTimeVectorNode", "4,4,4" ),
			( 0xe009774be7bd, "FxDynamicLuminanceMaterialNode", "4,4,4,4,1,8,4,4,4,1,4,4,4,4,4,1,1,s" ),
			( 0x90a683dc871b, "FxEffectTimeScaleVectorNode", "4,4,4" ),
			( 0x42d7f0c46bde, "FxFirstLoopOnlyEmitNode", "" ),
			( 0x3ca18b959bca, "FxGameTimeInterpolateVectorNode", "4,4,1" ),
			( 0xdac82d9b2bad, "FxGameTimeVectorNode", "" ),
			( 0xd47883800b1f, "FxInfinityLifeNode", "4" ),
			( 0x1d12e506e1d7, "FxInterpolateLineVectorNode", "16,16,s" ),
			( 0x2ccdc3ed2f6e, "FxIntervalProbabilityEmitNode", "4,4,4,4,1,4,4,4,4,4,4,4,4,s" ),
			( 0x4499d0fddfe8, "FxKeyframeVectorNode", "4,4,4,4,4,4,4,4,4,4,4,4,4,4,4" ),
			( 0xaa67cb565c60, "FxLightInfluenceMaterialNode", "4,4,4,4,4,1,4,1,4,1,4,1,4,4,4,1,1,s" ),
			( 0xa0fd6253326b, "FxLightVectorNode", "1,1,1" ),
			( 0x3770626249de, "FxLodVectorNode", "4,4,4,4,4" ),
			( 0xe80aac9a939b, "FxModelPrimitiveShapeNode", "16,4,1,1,1,1,1,1,16,16,8,4,1,4" ),
			( 0x8007c2711730, "FxModelShapeNode", "16,4,1,1,4,4,16,16,8,4" ),
			( 0x61d75b06ca22, "FxModuleGraph", "4,16,16,4,1,8,4,4,4,4,4" ),
			( 0xf4173d852e1c, "FxMultiplyVectorNode", "4,1,1,1,1" ),
			( 0x2aa4e17cda94, "FxNumLodEmitNode", "1,4,4,4,4,4,4,4" ),
			( 0x4140d5926e22, "FxOrientationAnimeVectorNode", "4,4,16,16,1,4,16,16" ),
			( 0x56e1de3a80a2, "FxOrientationVectorNode", "4,4,4,4" ),
			( 0x8981e60dfc67, "FxOscillateVectorNode", "16,4,4,4,1" ),
			( 0x162c431c53ea, "FxPlaneRotShapeNode", "16,4,s,16,4,4,4,4,1,1,1,16,16,4,1,4,4,4" ),
			( 0x3f1f45c1f30a, "FxPlaneShapeNode", "16,4,4,4,4,4,1,1,1,16,16,4,16,1,4,4" ),
			( 0xfdcc63830df5, "FxPointLightShapeNode", "16,1,4,1,4,1,1,1,16,16,16,1,4,4,4,4,4,16,16,4,s,4" ),
			( 0xcf00d3f362c5, "FxPoolVectorNode", "1,1,s" ),
			( 0x328abc5662e9, "FxRandomLifeNode", "4,4,4,4" ),
			( 0xc3c76ab27693, "FxRandomVectorNode", "4,1,1,4,4,16,16,4,1" ),
			( 0xc9e4bb31d77f, "FxReceiveLifeNode", "4,4,4,4,s" ),
			( 0x809831a54def, "FxReceiveNumEmitNode", "4,s" ),
			( 0x1cd77d3e83f4, "FxReceiveVectorNode", "1,16,4,1,1,1,1,1,1,s" ),
			( 0x445736456739, "FxRibbonShapeNode", "16,4,1,1,4,4,1,16,16,4,4,1,4,4,4,4,4,4,4" ),
			( 0x88e5eb8abee4, "FxScrollAnimationMaterialNode", "4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,4,s,4,4,4,s,4,4,4" ),
			( 0x26188e522023, "FxSoundCallProgramEffectNode", "1,1,1,1,1,1,1,1,4,4,8,s,s" ),
			( 0x7bdb122e3868, "FxSoundCallShapeNode", "16,4,1,1,16,16,4,s,s" ),
			( 0xd8d8955f7246, "FxSpotLightShapeNode", "4,16,4,1,4,1,1,1,1,4,4,16,16,16,1,4,4,4,4,4,16,16,4,4,s,s,4,4,4,4,4" ),
			( 0xf86194779ff9, "FxSpreadVectorNode", "4,4,4,4,1,1,1,4,4,4,16" ),
			( 0x7ebbf845a712, "FxSprite2DShapeNode", "16,4,4,4,4,4,4,1,1,1,16,16,4,4,1,s" ),
			( 0x87eba51c93dc, "FxSpriteRotShapeNode", "16,4,4,4,1,1,1,16,16,4,1,1,4,4" ),
			( 0x8438c31e5c16, "FxSpriteShapeNode", "16,4,4,4,1,1,1,16,16,4,4,4" ),
			( 0x04760b18d6a3, "FxTimeCircleVectorNode", "4" ),
			( 0xe64ae08647e7, "FxTimeScaleVectorNode", "4,1,1,1,1,4" ),
			( 0x9e5bbc411d37, "FxTrailShapeNode", "4,1,4,4,4,4,16,4,4,1,4,4,1,16,16,4,4,1,4,1,4,4" ),
			( 0xb242b2105308, "FxUVAnimeIntervalVectorNode", "4,1,4,4,1,1,1,1,4,4,1" ),
			( 0xb4f04ae19f65, "FxUVMapRandomVectorNode", "4,4,1,1,4,4" ),
			( 0x3a880680f7c8, "FxUVMapVectorNode", "4,4,1,1,16" ),
			( 0x28aa6a621d6b, "FxUniformAccelTimeVectorNode", "" ),
			( 0x9d13f7cb5a60, "FxUniformAccelVectorNode", "" ),
			( 0x9a5329c60ebc, "FxUniformVelocityTimeVectorNode", "" ),
			( 0x697609fd2ae8, "FxUniformVelocityVectorNode", "" ),
			( 0x5625ed3d97f6, "FxVelocityVerletVectorNode", "4,4,1,4,4,16,4,4,4,4" ),
			( 0x3747882cf671, "FxWindEmitNode", "4,4,4,4,4,4" ),
			( 0x77e9dcad4fb3, "SsdGeneralLocusProgramEffectNode", "1,16,4,1,4,4,4,4,8,16,1" ),
			( 0x5d65ae3ff36b, "TppCameraShakeProgramEffectNode", "4,4,4,1,4,4,s,4" ),
			( 0x849b831c711e, "TppConstantSkyMaterialNode", "4,4,4,s" ),
			( 0x400e1ae9ebcf, "TppDropletProgramEffectNode", "4,1,4,4" ),
			( 0x981479f74e0f, "TppFireLightProgramEffectNode", "4,4,1,4,16,4,4" ),
			( 0xe53eb3f7770b, "TppFireMaterialNode", "4,4,4,4,4,4,4,8,4,16,4,4,4,4,4,4,4,4,4,8,4,4,4,4,1,4,4,4,4,1,s" ),
			( 0xefc55c205536, "TppLensFlareProgramEffectNode", "4,4,1,8,s,4,4,4,4,16,s,1,4,4" ),
			( 0x244cd42b24a3, "TppLensFlareShapeNode", "16,4,4,1,8,s,1,16,16,8,1,4" ),
			( 0x1349fdee048d, "TppLightProbeProgramEffectNode", "16,4,1,4,4,4,4,4,4,1,4,4,4" ),
			( 0x10c82e60bf85, "TppLiquidMaterial2Node", "4,4,4,4,8,4,s,1,4,1,4,4,4,4,4,4,4,4,4,4,4,4,4,1,4,4,4,4,1,1,s,4" ),
			// These three only Ground Zeroes has: an older liquid, a smoke, and what its windows break into
			( 0x6e140f8a4aa5, "TppLiquidMaterialNode", "16,4,4,4,4,4,4,4,4,4,1,1,1,4,4,4,4,4,4,1,s" ),
			( 0x1dd3880501ec, "Unnamed_1dd3880501ec", "4,16,4,4,4,16,4,1,4,s" ),
			( 0x82d37eddb6be, "Unnamed_82d37eddb6be", "1,1,1,8,4,s,s,s" ),
			( 0x1b666a7d5efa, "TppRainMaterialNode", "1,16,1,4,s,1,16,16,s,1,4,4,4" ),
			( 0x0e034b0843a9, "TppScatteringMaterialNode", "4,4,4,1,4,s" ),
			( 0xadf72425439a, "TppSmokeMaterialNode", "4,4,4,4,8,1,4,1,4,s" ),
			( 0xc45fcd162397, "TppSpecularLightInfluenceMaterialNode", "4,4,4,4,4,s,1,4,4,1,4,s" ),
			( 0xfa23bd2fd379, "TppWeatherScrollAnimationMaterialNode", "4,4,4,4,4,4,4,4,4,4,s,4,4,4,s,4,4,4" ),
			( 0x1a6d8b82f4f5, "Unnamed_1a6d8b82f4f5", "16,1,s,4" ),
			( 0x1fc548590023, "Unnamed_1fc548590023", "1,1,1,1,16,16,16,16,s" ),
			( 0x240246d32803, "Unnamed_240246d32803", "4,1,1,1,1" ),
			( 0x6120291d1c21, "Unnamed_6120291d1c21", "1,s,16" ),
			( 0x8b9ccefd036f, "Unnamed_8b9ccefd036f", "4,1" ),
			( 0x951926917be9, "Unnamed_951926917be9", "4,4,4,1,4" ),
			( 0xa19c5ab35d73, "Unnamed_a19c5ab35d73", "4,4,4,16,16,4,1" ),
			( 0xc562fcbd414e, "Unnamed_c562fcbd414e", "1" ),
			( 0xded2f51ac0b4, "Unnamed_ded2f51ac0b4", "4,4" ),
			( 0xf4f176d36f96, "Unnamed_f4f176d36f96", "4,1,4,4,4,1" ),
			( 0xa37723c4be1d, "WindFxVectorNode", "4,1,4" ),
		};
	}
}
