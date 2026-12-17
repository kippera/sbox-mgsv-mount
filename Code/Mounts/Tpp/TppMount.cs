namespace FoxEngine.Mounts.Tpp;

/// <summary>Metal Gear Solid V: The Phantom Pain. Stage 0 placeholder: archives are indexed in a later step.</summary>
public sealed class TppMount : BaseGameMount
{
	public override string Ident => "mgsvtpp";
	public override string Title => "Metal Gear Solid V: The Phantom Pain";

	const long AppId = 287700;
	public override long? SteamAppId => AppId;

	protected override void Initialize( InitializeContext context )
	{
		IsInstalled = context.IsAppInstalled( AppId );
	}

	protected override Task Mount( MountContext context )
	{
		IsMounted = false;
		return Task.CompletedTask;
	}
}
