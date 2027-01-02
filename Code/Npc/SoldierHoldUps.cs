namespace FoxEngine.Npc;

/// <summary>
/// Whom the player at this machine holds a gun on (only here is it known where they aim): told to the host, which decides
/// whether the soldier gives up (<see cref="MgsvSoldier.PointedAt"/>). An MGSV gun has to be raised to the eye, any other
/// only pointed; one who has given up stays so while a gun is kept roughly on him.
/// </summary>
internal sealed class SoldierHoldUps : GameObjectSystem<SoldierHoldUps>
{
	/// <summary>How far off a man held up still counts as watched, metres.</summary>
	internal const float Watching = 12f;

	/// <summary>How long the gun has to be on him, seconds.</summary>
	const float Steady = 0.35f;

	MgsvSoldier target;
	TimeSince onTarget;
	TimeUntil nextTick;

	public SoldierHoldUps( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 3, Tick, "MGSV soldiers held up" );
	}

	void Tick()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || nextTick > 0 ) return;
		nextTick = 0.1f;
		MgsvSoldier aimedAt = null;
		if ( Armed( out var player, out bool aiming ) && Scene.Camera is { } camera && camera.IsValid() )
		{
			var ray = new Ray( camera.WorldPosition, camera.WorldRotation.Forward );
			float nearest = float.MaxValue;
			foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
			{
				float metres = soldier.WorldPosition.Distance( player.WorldPosition ) / SoldierSettings.Metre;
				if ( metres > Watching || soldier.Health <= 0 || soldier.KnockedOut ) continue;
				if ( soldier.HeldUp )
				{
					if ( Vector3.GetAngle( ray.Forward, soldier.WorldPosition + Vector3.Up * 45f - ray.Position ) < 30f && Clear( player, soldier ) ) soldier.PointedAt( player.GameObject );
				}
				else if ( aiming && metres < nearest && metres <= SoldierSettings.HoldUpRange && OnBody( ray, soldier ) && Clear( player, soldier ) )
				{
					nearest = metres;
					aimedAt = soldier;
				}
			}
		}
		if ( aimedAt != target ) { target = aimedAt; onTarget = 0; }
		if ( target is null || onTarget < Steady ) return;
		onTarget = 0;
		target.PointedAt( player.GameObject );
	}

	/// <summary>The player here with a gun in hand (something with a magazine), and whether it's raised.</summary>
	bool Armed( out PlayerController player, out bool aiming )
	{
		aiming = false;
		player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !player.IsValid() ) return false;
		var gun = player.GameObject.Root.GetComponentsInChildren<BaseCombatWeapon>().FirstOrDefault( w => w.IsHeld && w.ClipMaxSize > 0 );
		if ( !gun.IsValid() ) return false;
		aiming = gun is not MgsvGun mgsv || mgsv.Aiming;
		return true;
	}

	static bool OnBody( Ray ray, MgsvSoldier soldier )
	{
		foreach ( float height in new[] { 20f, 40f, 62f } )
		{
			var to = soldier.WorldPosition + Vector3.Up * ( soldier.Crouched ? height * 0.6f : height ) - ray.Position;
			float along = Vector3.Dot( to, ray.Forward );
			if ( along > 0 && ( to - ray.Forward * along ).Length < 15f ) return true;
		}
		return false;
	}

	bool Clear( PlayerController player, MgsvSoldier soldier )
	{
		var hit = Scene.Trace.Ray( player.EyePosition, soldier.WorldPosition + Vector3.Up * ( soldier.Lying ? 10f : 45f ) )
			.IgnoreGameObjectHierarchy( player.GameObject.Root ).WithoutTags( "trigger", "playerclip" ).Run();
		return !hit.Hit || hit.GameObject.IsValid() && hit.GameObject.Root == soldier.GameObject.Root;
	}
}
