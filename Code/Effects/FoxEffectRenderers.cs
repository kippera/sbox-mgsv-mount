using FoxEngine.Formats;

namespace FoxEngine.Effects;

/// <summary>
/// The engine particle effects every <see cref="FoxEffect"/> draws with, shared scene-wide: one per (texture cell, blend)
/// for sprites and planes, one per model for debris, one for point lights. They sit at the world origin under one local
/// object ("fox effects", never networked or saved) and hold particles in world space, so any number of effect
/// instances reuse them instead of each making its own objects. Made when first needed, kept for the scene.
/// </summary>
internal static class FoxEffectRenderers
{
	readonly record struct Key( VfxShapeKind Kind, object Source, int Slot, bool Additive, bool Lit );

	static readonly Dictionary<Key, ParticleEffect> renderers = new();
	static GameObject root;

	/// <summary>The shared renderer for a shape's cell slot (its texture cells, or its model).</summary>
	public static ParticleEffect Get( Scene scene, VfxShape shape, FoxEffectLibrary.Cells cells, Model model, int slot )
	{
		if ( scene is null ) return null;
		if ( !root.IsValid() || root.Scene != scene )
		{
			renderers.Clear();
			root = scene.CreateObject( true );
			root.Name = "fox effects";
			root.NetworkMode = NetworkMode.Never;
			root.Flags |= GameObjectFlags.NotSaved;
			root.WorldTransform = global::Transform.Zero;
		}
		var material = shape.Material;
		var key = shape.Kind switch
		{
			VfxShapeKind.Light => new Key( VfxShapeKind.Light, null, 0, false, false ),
			VfxShapeKind.Model => new Key( VfxShapeKind.Model, model, 0, false, false ),
			_ => new Key( shape.Kind, cells, cells is { Count: > 1 } ? slot : 0, material?.Additive == true, material?.Lit == true ),
		};
		int capacity = Math.Max( 64, FoxEffectSettings.MaxTotal );
		if ( renderers.TryGetValue( key, out var existing ) && existing.IsValid() )
		{
			if ( existing.MaxParticles < capacity ) existing.MaxParticles = capacity;
			return existing;
		}

		var go = new GameObject( root, true, $"{key.Kind} {( cells is null ? model?.ResourceName ?? "" : "cells" )} {key.Slot}" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotSaved;
		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = capacity;
		effect.Lifetime = 1000000f;
		effect.StartVelocity = 0f;
		effect.ApplyColor = false;
		effect.ApplyShape = false;
		effect.ApplyRotation = false;
		effect.ApplyAlpha = false;

		switch ( key.Kind )
		{
			case VfxShapeKind.Light:
			{
				var light = go.AddComponent<ParticleLightRenderer>();
				light.Scale = 1f;
				light.Brightness = 1f;
				light.UseParticleColor = true;
				light.MaximumLights = 8;
				light.CastShadows = false;
				break;
			}
			case VfxShapeKind.Model:
			{
				var models = go.AddComponent<ParticleModelRenderer>();
				if ( model is not null ) models.Choices = new List<ParticleModelRenderer.ModelEntry> { model };
				models.Scale = 1f;
				models.CastShadows = false;
				break;
			}
			default:
			{
				var sprite = go.AddComponent<ParticleSpriteRenderer>();
				var texture = cells?.Get( key.Slot );
				sprite.Sprite = Sprite.FromTexture( texture ?? Texture.White );
				sprite.Additive = key.Additive;
				sprite.Lighting = key.Lit;
				sprite.Shadows = false;
				sprite.Scale = 1f;
				sprite.DepthFeather = 8f;
				sprite.SortMode = sprite.Additive ? ParticleSpriteRenderer.ParticleSortMode.Unsorted : ParticleSpriteRenderer.ParticleSortMode.ByDistance;
				sprite.Alignment = key.Kind == VfxShapeKind.Plane ? ParticleSpriteRenderer.BillboardAlignment.Particle : ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;
				break;
			}
		}
		renderers[key] = effect;
		return effect;
	}
}
