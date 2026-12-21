namespace FoxEngine.Npc;

/// <summary>
/// A walker's or the D-Horse's animation graph (vehicle.ag below its model, <see cref="Resource.VehicleGraphLoader"/>):
/// put on its renderer the first time it's wanted. Without one (a model built before it, a graph the engine refused)
/// the machine plays its baked clips by name, cutting from one to the next.
/// </summary>
internal static class VehicleGraph
{
	/// <summary>True with the graph on the renderer; it's looked for once.</summary>
	public static bool Use( SkinnedModelRenderer renderer, ref Sandbox.Animation.Graph graph, ref bool tried )
	{
		if ( !tried )
		{
			tried = true;
			if ( renderer.Model?.ResourcePath is { Length: > 0 } model )
				graph = Sandbox.Animation.Graph.Load( $"{model}/{Resource.VehicleGraphLoader.ChildName}" );
			if ( graph is null ) Log.Info( $"MGSV {renderer.GameObject.Name}: no animation graph; its clips cut from one to the next" );
		}
		if ( graph is null ) return false;
		if ( !renderer.UseAnimGraph || renderer.Animation.Graph != graph )
		{
			renderer.Animation.Graph = graph;
			renderer.UseAnimGraph = true;
		}
		return true;
	}
}
