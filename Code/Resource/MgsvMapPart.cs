using FoxEngine.Formats;

namespace FoxEngine;

/// <summary>A part of a level's thing that turns on its own (a searchlight's foot, fork and head): how it looks off, on and broken.</summary>
[Title( "MGSV Map Part" ), Category( "Metal Gear Solid V" ), Icon( "flashlight_on" )]
public sealed class MgsvMapPart : Component
{
	// By MapLook, drawn with a shadow and without one (glass, glow); null where a look has nothing

	[Property] public List<Model> Shadowed { get; set; } = new();
	[Property] public List<Model> Clear { get; set; } = new();
	[Property] public ModelRenderer Body { get; set; }
	[Property] public ModelRenderer Glass { get; set; }

	/// <summary>Null for nothing at all.</summary>
	internal void Show( MapLook? look )
	{
		Set( Body, Shadowed, look );
		Set( Glass, Clear, look );
	}

	static void Set( ModelRenderer renderer, List<Model> looks, MapLook? look )
	{
		if ( !renderer.IsValid() ) return;
		var model = look is { } which && (int)which < looks.Count ? looks[(int)which] : null;
		if ( model is not null ) renderer.Model = model;
		renderer.Enabled = model is not null;
	}
}
