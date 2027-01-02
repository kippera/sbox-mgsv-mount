namespace FoxEngine.Npc;

/// <summary>
/// Sleep gas (stage 3e: an <see cref="MgsvUav"/>'s gas shells, <see cref="UavCloud"/>): stamina only, as the game's
/// ATK_UavSleepGusGrenade has it, so a soldier left in the cloud is knocked out cold by the usual path
/// (<see cref="KnockOut"/>), and wakes after the faint time.
/// </summary>
public sealed partial class MgsvSoldier
{
	TimeSince sinceCough = 10f;

	/// <summary>Takes <paramref name="stamina"/> from him for gas breathed in (host); at none he is out.</summary>
	internal void InhaleGas( float stamina, Vector3 from )
	{
		if ( IsProxy || Health <= 0 || KnockedOut || stamina <= 0 || Masked ) return;
		Stamina = MathF.Max( 0f, Stamina - stamina );
		sinceWinded = 0;
		if ( Stamina <= 0 )
		{
			bool front = Vector3.Dot( WorldRotation.Forward.WithZ( 0 ), ( from - WorldPosition ).WithZ( 0 ) ) >= 0f;
			KnockOut( front, asleep: true );
			return;
		}
		if ( sinceCough > 2.5f )
		{
			sinceCough = 0;
			Grunt( false );
		}
	}
}
