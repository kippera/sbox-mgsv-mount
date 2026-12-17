namespace FoxEngine.Mounts.Gz;

/// <summary>Metal Gear Solid V: Ground Zeroes. Stage 0 placeholder: archives are indexed in a later step.</summary>
public sealed class GzMount : BaseGameMount
{
	public override string Ident => "mgsvgz";
	public override string Title => "Metal Gear Solid V: Ground Zeroes";

	const long AppId = 311340;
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
