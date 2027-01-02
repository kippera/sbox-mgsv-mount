using FoxEngine.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// A soldier with a rocket launcher on his back. In a fight, with his enemy in plain sight, far enough off and none of
/// his own near them, he puts his gun away for it, takes aim, and fires the launcher's own round
/// (<see cref="MgsvProjectile"/>: its speed, its fall, its blast). Another only after fitting it, ten seconds on one knee.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>Rockets he has left, the loaded one among them (host).</summary>
	internal int Rockets { get; set; } = 4;
	internal bool RocketLoaded { get; set; } = true;
	internal TimeUntil NextRocket { get; set; } = 3f;

	/// <summary>The launcher in his hands, or back on his back (host, while his schedule is the rocket's).</summary>
	internal bool WantsLauncher { set => heavyWanted = value; }

	/// <summary>Changing between gun and launcher.</summary>
	internal bool ChangingOver => heavySwapping;

	/// <summary>Nearest and furthest he fires one at somebody, metres.</summary>
	internal const float RocketNearest = 14f, RocketFarthest = 120f;

	TimeUntil nextRocketLook;

	/// <summary>Host, each look: breaks off for a rocket when there is a chance of one.</summary>
	void MindRocket()
	{
		if ( !HasLauncher || nextRocketLook > 0 || ActiveSchedule is SoldierRocketSchedule ) return;
		nextRocketLook = 0.7f;
		if ( RocketDue() ) EndCurrentSchedule();
	}

	bool RocketDue()
	{
		if ( !HasLauncher || Rockets <= 0 || NextRocket > 0 || !SoldierSettings.Shoot || HoldsFire || Following || Casualty is not null || Reacting || ActionPlaying ) return false;
		return Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() && SeesTarget && RocketIsClear( SpottedTarget );
	}

	/// <summary>Whether a rocket at them would get there, and hurt none of his own (host).</summary>
	internal bool RocketIsClear( GameObject target )
	{
		float metre = SoldierSettings.Metre;
		var from = EyePosition + WorldRotation.Forward * 12f;
		var aim = CalculateAimPoint( target );
		float distance = from.Distance( aim );
		if ( distance < RocketNearest * metre || distance > RocketFarthest * metre || SquadFire.FriendInLine( this, from, aim, 2f ) ) return false;
		float blast = MathF.Max( RocketNumbers?.BlastRadius ?? 0f, 4f * metre ) + 1.5f * metre;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc != this && npc.Health > 0 && npc.WorldPosition.Distance( aim ) < blast && GetDisposition( npc.GameObject ) == Disposition.Friendly ) return false;
		if ( Faction == Factions.Ally )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				if ( player.WorldPosition.Distance( aim ) < blast ) return false;
		var check = Scene.Trace.Sphere( 4f, from, aim ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "debris", "ragdoll" ).Run();
		return !check.Hit || check.GameObject.IsValid() && check.GameObject.Root == target.Root;
	}

	/// <summary>Host: the player's launcher of his, kept out of the world for its round's numbers.</summary>
	MgsvGun RocketNumbers
	{
		get
		{
			if ( !heavyNumbers.IsValid() )
			{
				if ( heavyPrefab is null ) return null;
				heavyNumbers = GameObject.Clone( heavyPrefab, new CloneConfig { Transform = global::Transform.Zero, StartEnabled = false, Name = "mgsv_launcher_numbers" } );
				if ( !heavyNumbers.IsValid() ) return null;
				heavyNumbers.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
			}
			return heavyNumbers.GetComponent<MgsvGun>( true );
		}
	}

	/// <summary>Host: fires at <paramref name="target"/>, a little off.</summary>
	internal void FireRocket( GameObject target )
	{
		if ( RocketNumbers is not { } numbers || !CarryTransform( InHand, out var launcher ) ) return;
		var muzzle = heavyInfo is not null && heavyInfo.Points.TryGetValue( "muzzle", out var point ) ? launcher.PointToWorld( point.Position ) : launcher.Position;
		var aim = CalculateAimPoint( target );
		// Allowing for its fall on the way
		float seconds = muzzle.Distance( aim ) / MathF.Max( numbers.RoundSpeed, 1f );
		if ( !numbers.Guided ) aim += Vector3.Up * 0.5f * numbers.RoundGravity * seconds * seconds;
		var direction = ( Rotation.LookAt( aim - muzzle ) * Rotation.From( Game.Random.Float( -0.9f, 0.9f ), Game.Random.Float( -1.3f, 1.3f ), 0f ) ).Forward;
		// Not out of a wall his launcher reaches into
		var eye = EyePosition;
		var reach = Scene.Trace.Ray( eye, muzzle ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "debris" ).Run();
		var round = MgsvProjectile.Launch( numbers, reach.Hit ? eye : muzzle, direction, numbers.Guided ? target : null, GameObject );
		if ( SoldierSettings.RocketDamage > 0f && round.IsValid() ) round.BlastDamage = SoldierSettings.RocketDamage;
		Rockets--;
		RocketLoaded = false;
		RocketFired( muzzle, direction );
		EmitStimulus( StimulusKinds.Gunshot, 4000f, 1.5f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RocketFired( Vector3 muzzle, Vector3 direction )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( heavyFlash is not null ) Effects.MgsvEffects.Play( heavyFlash, muzzle, Rotation.LookAt( direction ) );
		if ( heavyBackFire is not null )
		{
			var behind = muzzle - direction * 1f * SoldierSettings.Metre;
			if ( heavyInfo?.Effects.FirstOrDefault( e => e.Name.StartsWith( "BackFire", StringComparison.Ordinal ) )?.Point is { } name && heavyInfo.Points.TryGetValue( name, out var point )
				&& CarryTransform( InHand, out var launcher ) ) behind = launcher.PointToWorld( point.Position );
			Effects.MgsvEffects.Play( heavyBackFire, behind, Rotation.LookAt( -direction ) );
		}
		SoldierArms.PlayShot( heavySound, muzzle );
	}

	BaseSchedule SelectRocket()
	{
		if ( !RocketDue() ) return null;
		SquadFire.Release( this );
		SquadSystem.ReleaseClaim( this );
		return GetSchedule<SoldierRocketSchedule>();
	}
}

/// <summary>Out with the launcher, one rocket, and back to his gun.</summary>
public sealed class SoldierRocketSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		AddTask( new SoldierRocketTask() );
	}

	protected override void OnEnd()
	{
		if ( Npc is not MgsvSoldier soldier ) return;
		soldier.WantsLauncher = false;
		if ( soldier.NextRocket <= 0 ) soldier.NextRocket = 4f;
	}
}

public sealed class SoldierRocketTask : BaseTask
{
	/// <summary>He holds his aim this long, and gives up this long after losing them, seconds.</summary>
	const float Aims = 1.1f, Waits = 3f;

	TimeSince started, aiming, sinceClear, fired;
	bool reloading, done;

	protected override void OnStart()
	{
		started = aiming = sinceClear = fired = 0;
		reloading = done = false;
		if ( Npc is not MgsvSoldier soldier ) return;
		soldier.WantsLauncher = true;
		SquadSchedules.Rise( soldier );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier || !soldier.HasLauncher ) return TaskResult.Failed;
		if ( soldier.Reacting ) return TaskResult.Success;
		// Away again, and only then on to something else
		if ( done )
		{
			if ( fired > 0.7f ) soldier.WantsLauncher = false;
			return fired > 5f || fired > 0.7f && !soldier.LauncherInHand && !soldier.ChangingOver && !soldier.ActionPlaying ? TaskResult.Success : TaskResult.Running;
		}
		var target = soldier.SpottedTarget;
		bool sees = target.IsValid() && soldier.SeesTarget;
		if ( sees ) soldier.TurnToward( soldier.TargetPoint );
		if ( !soldier.LauncherInHand || soldier.ActionPlaying )
		{
			if ( started > 18f ) return TaskResult.Failed;
			aiming = sinceClear = 0;
			return TaskResult.Running;
		}
		if ( !soldier.RocketLoaded )
		{
			// (the clip has just ended, or is to start)
			if ( reloading ) soldier.RocketLoaded = true;
			else soldier.PlayAction( MotionRoles.RocketReload );
			reloading = true;
			aiming = sinceClear = 0;
			return TaskResult.Running;
		}
		bool clear = sees && soldier.RocketIsClear( target );
		if ( clear ) sinceClear = 0;
		else aiming = 0;
		if ( sinceClear > Waits ) { Finish( soldier, 4f ); return TaskResult.Running; }
		if ( !clear || aiming < Aims || !soldier.TurnToward( soldier.TargetPoint, 12f ) ) return TaskResult.Running;
		soldier.FireRocket( target );
		Finish( soldier, MathF.Max( SoldierSettings.RocketGap, 1f ) * Game.Random.Float( 0.8f, 1.4f ) );
		return TaskResult.Running;
	}

	void Finish( MgsvSoldier soldier, float wait )
	{
		done = true;
		fired = 0;
		soldier.NextRocket = wait;
	}
}
