namespace FoxEngine.Npc;

/// <summary>
/// A vehicle's seats, pressed through its body: looking at it and pressing Use takes the free seat nearest the look
/// (the driver's when looking at the wheel, a passenger's further back), with that seat's prompt. Each seat's chair sits
/// on its own seat object, so it counts only whoever sits there; the body's colliders are what the look finds.
/// </summary>
public sealed class MgsvVehicleSeats : Component, Component.IPressable
{
	[Property] public List<BaseChair> Seats { get; set; } = new();

	BaseChair Pick( IPressable.Event e )
	{
		if ( e.Source is not PlayerController player ) return null;
		var ray = e.Ray ?? player.EyeTransform.ForwardRay;
		BaseChair best = null;
		float nearest = float.MaxValue;
		foreach ( var chair in Seats )
		{
			if ( !chair.IsValid() || !chair.CanEnter( player ) ) continue;
			var at = ( chair.SeatPosition ?? chair.GameObject ).WorldPosition;
			var along = MathF.Max( 0f, ( at - ray.Position ).Dot( ray.Forward ) );
			float off = ( at - ( ray.Position + ray.Forward * along ) ).Length;
			if ( off < nearest ) { nearest = off; best = chair; }
		}
		return best;
	}

	bool IPressable.CanPress( IPressable.Event e ) => Pick( e ) is not null;

	bool IPressable.Press( IPressable.Event e ) => Pick( e ) is { } chair && chair.Press( e );

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> Pick( e ) is { } chair ? new IPressable.Tooltip( chair.TooltipTitle, chair.TooltipIcon, chair.TooltipDescription ) : null;
}
