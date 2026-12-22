namespace FoxEngine.Npc;

/// <summary>
/// Gives the weapon on this object (a gun, support weapon or shield: any inventory item) the game's menu icon, shown in
/// the hotbar, the pickup line and the kill feed. The prefab keeps the texture's path (a mounted resource,
/// <see cref="Resource.WeaponIcons"/>: the path, since a mounted texture has no resource path of its own and would be
/// saved as nothing). Every machine loads it as the weapon is cloned or arrives (OnValidate runs then, even for a weapon
/// handed out holstered, made disabled so it doesn't wake till first drawn).
/// </summary>
[Title( "MGSV Weapon Icon" ), Category( "Metal Gear Solid V" ), Icon( "image" )]
public sealed class MgsvWeaponIcon : Component
{
	/// <summary>The icon's texture resource (mount://.../ui_wp_....vtex).</summary>
	[Property] public string Path { get; set; }

	protected override void OnValidate() => Apply();

	protected override void OnAwake() => Apply();

	/// <summary>Gives <paramref name="item"/> the icon at <paramref name="path"/> unless it has one; false when it won't load.</summary>
	public static bool Give( BaseInventoryItem item, string path )
	{
		if ( item is null || string.IsNullOrEmpty( path ) ) return false;
		if ( item.DisplayIcon is { IsValid: true } ) return true;
		if ( Texture.Load( path ) is not { IsValid: true, IsError: false } texture ) return false;
		item.DisplayIcon = texture;
		return true;
	}

	void Apply()
	{
		if ( string.IsNullOrEmpty( Path ) ) return;
		Give( Components.Get<BaseInventoryItem>( FindMode.EverythingInSelf ), Path );
	}
}
