namespace FoxEngine.Npc;

/// <summary>
/// One of the game's items (the equip menu's ITEM arm: a cardboard box, the NVG, a stealth camo, the Phantom Cigar, a
/// drug) as an inventory item (<see cref="Resource.ItemPrefab"/>). A first set: it is carried, shown and dropped, not yet
/// used. A box is worn over its holder, the cigar held in the hand; the rest are their icon only. What the game knows of
/// it (grade, name, description) is on its <see cref="MgsvEquipInfo"/>.
/// </summary>
[Title( "MGSV Item" ), Category( "Metal Gear Solid V" ), Icon( "inventory_2" )]
public sealed class MgsvItem : BaseCombatWeapon
{
	/// <summary>What the item is.</summary>
	public enum Kinds { Box, NightVision, StealthCamo, Cigar, Drug }

	[Property, Group( "MGSV" )] public Kinds Kind { get; set; }

	/// <summary>Its model (a mount:// weapon model), or empty for one the game has none for.</summary>
	[Property, Group( "MGSV" )] public string ModelPath { get; set; }

	/// <summary>How many are carried (the mount's choice; the game keeps its own in its executable); -1 for one never used up.</summary>
	[Property, Group( "MGSV" )] public int Count { get; set; } = -1;

	/// <summary>The grades the game has of it, lowest first (its <see cref="MgsvEquipInfo.Grade"/> is the lowest).</summary>
	[Property, Group( "MGSV" )] public List<int> Grades { get; set; } = new();

	/// <summary>The model as it lies in the world, shown only while nobody holds it.</summary>
	[Property, Group( "MGSV" )] public GameObject Dropped { get; set; }

	/// <summary>Where the cigar sits in view (forward, right, up from the eye; engine units).</summary>
	static readonly Vector3 HeldOffset = new( 12f, 6f, -6f );

	Model ItemModel => string.IsNullOrEmpty( ModelPath ) ? null : Model.Load( ModelPath ) is { IsError: false } m ? m : null;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Dropped.IsValid() && Dropped.Enabled == IsHeld ) Dropped.Enabled = !IsHeld;
	}

	// Not used yet: nothing happens on a press
	protected override bool WantsPrimaryAttack() => false;

	public override void PrimaryAttack() { }

	public override bool CanPrimaryAttack() => false;

	public override bool CanSecondaryAttack() => false;

	/// <summary>Nothing to aim.</summary>
	public override void DrawCrosshair( Painter painter, Vector2 center ) { }

	/// <summary>The cigar held up in view; nothing else shows in first person (a box is worn, the rest have no model).</summary>
	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Kind != Kinds.Cigar || Holder is not PlayerController || ItemModel is not { } model ) return;
		var go = new GameObject( GameObject, false, "MGSV view model" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		var item = new GameObject( go, true, "item" );
		item.LocalPosition = HeldOffset - model.Bounds.Center;
		var renderer = item.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		go.Enabled = true;
		ViewModel = go;
	}

	/// <summary>A box over its holder, standing on the ground at his feet; the cigar in his right hand.</summary>
	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( HolderRenderer is not { } holder || ItemModel is not { } model ) return;
		GameObject go;
		if ( Kind == Kinds.Box )
		{
			go = new GameObject( holder.GameObject, true, "MGSV world model" );
			go.LocalPosition = new Vector3( -model.Bounds.Center.x, -model.Bounds.Center.y, -model.Bounds.Mins.z );
		}
		else if ( Kind == Kinds.Cigar )
		{
			go = new GameObject( holder.GetBoneObject( "hold_r" ) ?? holder.GameObject, true, "MGSV world model" );
			go.LocalPosition = -model.Bounds.Center;
		}
		else return;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.AddComponent<ModelRenderer>().Model = model;
		WorldModel = go;
	}
}
