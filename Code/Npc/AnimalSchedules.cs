using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// An animal's one schedule (<see cref="MgsvAnimal"/>): it runs the animal's own state machine every frame, so the
/// engine's senses never interrupt it (the animal looks and listens itself).
/// </summary>
public sealed class AnimalSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Idle;
	public override bool Interruptible => false;

	protected override void OnStart() => AddTask( new AnimalBehaveTask() );
}

/// <summary>Runs <see cref="MgsvAnimal.Behave"/> for as long as the animal lives.</summary>
public sealed class AnimalBehaveTask : BaseTask
{
	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvAnimal animal ) return TaskResult.Failed;
		animal.Behave();
		return TaskResult.Running;
	}
}
