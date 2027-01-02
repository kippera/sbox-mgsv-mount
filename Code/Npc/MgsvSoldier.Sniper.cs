using FoxEngine.Formats;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace FoxEngine.Npc;

/// <summary>
/// A soldier with a sniper rifle. He keeps his place: standing watch he sweeps slowly with his scope, which sees far and
/// narrowly (the game's "sniping" sight, reaching on to <see cref="SoldierSettings.SniperRange"/>), and looks at what he
/// noticed through it rather than walking over. In a fight he joins no squad. He takes aim, his scope glinting at whoever
/// he has in it (the game's flare and its sound), fires one hard shot where they were a tenth of a second before, and
/// works the bolt. With nobody in sight for a while he looks for a better place nearby.
/// </summary>
public sealed partial class MgsvSoldier
{
	/// <summary>Looking through his scope, and holding it on somebody he is about to shoot. Synced for the pose and the glint.</summary>
	[Sync( SyncFlags.FromHost )] public bool Scoping { get; set; }
	[Sync( SyncFlags.FromHost )] public bool TakingAim { get; set; }

	internal SoldierFireStyle Style => IsSeated ? SoldierFireStyle.Rifle : fireStyle;
	SoldierFireStyle fireStyle = SoldierFireStyle.Rifle;

	internal bool IsSniper => Style.Sniper;

	/// <summary>How far off he opens fire, metres.</summary>
	internal float Reach => IsSniper ? MathF.Max( 20f, SoldierSettings.SniperRange ) : Style.Range;

	/// <summary>What he has his scope on while nobody is spotted: where to look (host); null: he sweeps.</summary>
	internal Vector3? ScopeOn { get; set; }

	/// <summary>Since a sniper last had his enemy in sight, and since he last went looking for a better place.</summary>
	internal TimeSince SinceInScope { get; set; } = 0;
	internal TimeSince SinceMoved { get; set; } = 0;

	/// <summary>The sweep each side of his facing, degrees, and how fast it goes (a slow pass: about 4 degrees a second).</summary>
	const float SweepAngle = 38f, SweepRate = 0.11f;
	float sweepFrom = -1f;

	/// <summary>Host, each frame before his gaze is picked: whether he has his eye to the scope.</summary>
	void UpdateScope()
	{
		bool still = !Animation.IsValid() || Animation.MoveVelocity.WithZ( 0 ).Length < 5f;
		Scoping = IsSniper && still && Health > 0 && !Reacting && !Following && !ActionPlaying && !Checking && Casualty is null && !KeepsSearchlight();
		if ( !Scoping ) TakingAim = false;
	}

	/// <summary>Where his scope points with nobody spotted.</summary>
	Vector3 ScopePoint()
	{
		if ( ScopeOn is { } on ) return on;
		if ( sweepFrom < 0f ) sweepFrom = Game.Random.Float( 0f, 60f );
		float yaw = MathF.Sin( ( Time.Now + sweepFrom ) * SweepRate ) * SweepAngle;
		return EyePosition + ( WorldRotation * Rotation.FromYaw( yaw ) ).Forward * 60f * SoldierSettings.Metre - Vector3.Up * 2.5f * SoldierSettings.Metre;
	}

	static SightSet scopeSight, scopeHeld;
	static float scopeRange;
	static SoldierSenses scopeSenses;

	/// <summary>
	/// What he sees through the scope: the game's narrow sniping cones, the last one reaching on to his range. Taller than
	/// the game's, as he sweeps only from side to side; held on somebody he has spotted, wide enough to follow them.
	/// </summary>
	SightSet ScopeSight( SoldierSenses senses )
	{
		if ( scopeSight is null || scopeRange != Reach || scopeSenses != senses )
		{
			var table = senses.Sight.TryGetValue( "sniping", out var sniping ) ? sniping : null;
			float near = table is null || table[SightBand.Indistinct].IsEmpty ? 70f : table[SightBand.Indistinct].Distance;
			float wide = table is null || table[SightBand.Indistinct].IsEmpty ? 8f : table[SightBand.Indistinct].HorizontalAngle;
			float narrow = table is null || table[SightBand.Far].IsEmpty ? 5f : table[SightBand.Far].HorizontalAngle;
			SightSet Make( float a, float b )
			{
				var set = new SightSet();
				set.Cones[(int)SightBand.Indistinct] = new SightCone( MathF.Min( near, Reach ), a, 50f );
				set.Cones[(int)SightBand.Dim] = new SightCone( Reach, b, 50f );
				return set;
			}
			scopeSight = Make( wide, narrow );
			scopeHeld = Make( 40f, 40f );
			scopeRange = Reach;
			scopeSenses = senses;
		}
		return Awareness == SoldierAwareness.Spotted ? scopeHeld : scopeSight;
	}

	/// <summary>A sniper's own ways in a fight, a search, or with something to look at; null: as any soldier.</summary>
	BaseSchedule SelectSniping()
	{
		ScopeOn = null;
		if ( !IsSniper ) return null;
		if ( Awareness == SoldierAwareness.Spotted && SpottedTarget.IsValid() || Phase >= SoldierPhase.Evasion && LastKnown is not null )
		{
			LeaveSquad();
			return GetSchedule<SoldierSnipeSchedule>();
		}
		if ( CheckPoint is not { } point || point.Distance( WorldPosition ) < 12f * SoldierSettings.Metre ) return null;
		var look = GetSchedule<SoldierScopeCheckSchedule>();
		look.Point = point;
		look.Startle = CheckStartle;
		CheckStartle = false;
		return look;
	}

	/// <summary>Whether a shot from where he stands would reach <paramref name="target"/> at <paramref name="aim"/>, past no friend (host).</summary>
	internal bool ShotIsClear( GameObject target, Vector3 aim )
	{
		if ( !SoldierSettings.Shoot || HoldsFire ) return false;
		var muzzle = Muzzle();
		float distance = muzzle.Distance( aim );
		if ( distance > Reach * SoldierSettings.Metre || SquadFire.FriendInLine( this, muzzle, aim, Spread( distance, Style.Spread ) ) ) return false;
		var check = Scene.Trace.Ray( muzzle, aim ).IgnoreGameObjectHierarchy( Own ).Run();
		return !check.Hit || check.GameObject.IsValid() && check.GameObject.Root == target.Root;
	}

	/// <summary>His one shot, at <paramref name="aim"/> (host).</summary>
	internal void Snipe( GameObject target, Vector3 aim )
	{
		if ( Magazine < 0 ) Magazine = FullMagazine;
		Round( Muzzle(), aim, target, Style.Spread );
		if ( --Magazine <= 0 ) StartReload();
	}

	/// <summary>A better place to shoot from: reachable, near, and with a clear view of <paramref name="where"/>; null when none was found.</summary>
	internal Vector3? VantagePoint( Vector3 where )
	{
		float metre = SoldierSettings.Metre;
		for ( int tries = 0; tries < 10; tries++ )
		{
			var want = WorldPosition + Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * Game.Random.Float( 5f, 22f ) * metre;
			if ( Scene.NavMesh.GetClosestPoint( want ) is not Vector3 point || point.Distance( where ) < 15f * metre ) continue;
			var seen = Scene.Trace.Ray( point + Vector3.Up * 60f, where + Vector3.Up * 45f ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "ragdoll", "trigger", "debris" ).Run();
			if ( seen.Hit && seen.Distance < point.Distance( where ) * 0.95f ) continue;
			if ( CoverFinder.Reachable( Scene, WorldPosition, point, 3f ) ) return point;
		}
		return null;
	}

	// The glint (every machine, for the camera there) ------------------------------------------------------------------

	const string GlintTexture = "/Assets/tpp/effect/vfx_pic/flare/fx_flr11_iy_alp_clp.ftex", GlintSound = "sfx_s_lensflare_flash";
	SpriteRenderer glint;
	float glintLevel;
	bool glintSeen, glintSounded, glintFailed;
	TimeUntil nextGlintLook;

	void UpdateGlint()
	{
		if ( Application.IsDedicatedServer ) return;
		float want = 0f;
		var eye = WorldPosition + Vector3.Up * EyeHeight;
		if ( Scoping && Scene.Camera is { } camera && camera.IsValid() )
		{
			var to = camera.WorldPosition - eye;
			float off = Vector3.GetAngle( ( GazePoint - eye ).WithZ( 0 ), to.WithZ( 0 ) );
			// Only whoever it points at, or nearly, sees the glass flash; close by it is a scope like any other
			float spread = TakingAim ? 14f : 9f;
			if ( off < spread && to.Length > 8f * SoldierSettings.Metre )
			{
				if ( nextGlintLook <= 0 )
				{
					nextGlintLook = 0.1f;
					var hit = Scene.Trace.Ray( eye, camera.WorldPosition ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "playercontroller", "trigger", "playerclip" ).Run();
					glintSeen = !hit.Hit || hit.Distance > to.Length - 20f;
				}
				if ( glintSeen ) want = ( TakingAim ? 1f : 0.35f ) * ( 1f - off / spread * 0.6f );
			}
		}
		if ( !TakingAim ) glintSounded = false;
		else if ( want > 0f && !glintSounded )
		{
			glintSounded = true;
			MgsvVehicleSounds.Play( GlintSound, eye, 1f, Reach );
		}
		glintLevel = glintLevel.LerpTo( want, MathF.Min( 1f, Time.Delta * 10f ) );
		if ( glintLevel < 0.02f || !Scene.Camera.IsValid() )
		{
			if ( glint.IsValid() && glint.Enabled ) glint.Enabled = false;
			return;
		}
		if ( !glint.IsValid() && !MakeGlint() ) return;
		glint.Enabled = true;
		var toCamera = Scene.Camera.WorldPosition - eye;
		glint.WorldPosition = eye + toCamera.Normal * 16f;
		// As large to the eye far off as near, trembling a little
		float size = toCamera.Length * 0.05f * glintLevel * ( 0.9f + 0.1f * MathF.Sin( Time.Now * 23f ) );
		glint.Size = new Vector2( size, size );
		glint.Color = Color.White.WithAlpha( MathF.Min( 1f, glintLevel * 1.2f ) );
	}

	bool MakeGlint()
	{
		if ( glintFailed ) return false;
		var texture = Resource.WeaponIcons.ResourceOf( Effects.MgsvEffects.Mount, GlintTexture ) is { } path ? Texture.Load( path ) : null;
		if ( texture is null || texture.IsError ) { glintFailed = true; return false; }
		var go = new GameObject( GameObject, true, "glint" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		glint = go.AddComponent<SpriteRenderer>();
		glint.Sprite = Sprite.FromTexture( texture );
		glint.Additive = true;
		glint.Lighting = false;
		glint.Shadows = false;
		return true;
	}
}

/// <summary>Looks at something through his scope from where he stands, and calls it in.</summary>
public sealed class SoldierScopeCheckSchedule : BaseSchedule
{
	public Vector3 Point { get; set; }
	public bool Startle { get; set; }

	public override int Priority => SchedulePriorities.Alert;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		if ( Npc is not MgsvSoldier soldier ) return;
		if ( Startle ) AddTask( new SoldierNoticeTask { Point = Point } );
		if ( SoldierRadio.Report( soldier, soldier.CheckCall ?? RadioLines.Glimpsed ) ) soldier.CheckReported = true;
		AddTask( new SoldierScopeTask { Point = Point, Duration = Game.Random.Float( 8f, 11f ) } );
		AddTask( new SoldierStandDownTask() );
	}

	protected override void OnEnd()
	{
		if ( Npc is MgsvSoldier soldier ) soldier.ScopeOn = null;
	}
}

/// <summary>Keeps his scope on a point, straying a little round it.</summary>
public sealed class SoldierScopeTask : BaseTask
{
	public Vector3 Point { get; set; }
	public float Duration { get; set; } = 8f;

	TimeSince started;

	protected override void OnStart()
	{
		started = 0;
		Npc.Movement?.Stop();
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		var aside = Vector3.Cross( ( Point - soldier.WorldPosition ).WithZ( 0 ).Normal, Vector3.Up );
		soldier.ScopeOn = Point + Vector3.Up * 40f + aside * MathF.Sin( started * 0.9f ) * MathF.Min( started, 4f ) * 0.02f * Point.Distance( soldier.WorldPosition );
		soldier.TurnToward( Point );
		return started >= Duration ? TaskResult.Success : TaskResult.Running;
	}
}

/// <summary>A sniper's fight: aims, shoots, works the bolt; watches where they were last; moves when he can't get at them.</summary>
public sealed class SoldierSnipeSchedule : BaseSchedule
{
	public override int Priority => SchedulePriorities.Combat;
	public override bool Interruptible => false;

	protected override void OnStart()
	{
		Npc.Movement?.Stop();
		AddTask( new SoldierSnipeTask() );
	}

	protected override void OnEnd()
	{
		if ( Npc is MgsvSoldier soldier ) soldier.TakingAim = false;
	}
}

public sealed class SoldierSnipeTask : BaseTask
{
	/// <summary>Hidden from him this long, he looks for another place; and no oftener than this, seconds.</summary>
	const float GivesUp = 9f, Settles = 14f;

	TimeSince started, aiming, walking;
	TimeUntil rested;
	bool moving;
	Vector3 held;

	protected override void OnStart()
	{
		started = 0;
		moving = false;
		rested = Game.Random.Float( 0.2f, 0.6f );
	}

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not MgsvSoldier soldier ) return TaskResult.Failed;
		var target = soldier.SpottedTarget;
		bool spotted = target.IsValid();
		if ( !spotted && ( soldier.LastKnown is null || started > 6f ) ) return TaskResult.Success;
		var point = spotted ? soldier.TargetPoint : soldier.LastKnown.Value + Vector3.Up * 40f;
		if ( !spotted ) soldier.ScopeOn = point;

		if ( moving )
		{
			bool there = soldier.Movement is not { } mover || mover.Status == Sandbox.Npcs.Layers.MovementLayer.MovementStatus.Arrived;
			if ( walking < 0.5f || !there && walking < 8f ) return TaskResult.Running;
			soldier.Movement?.Stop();
			moving = false;
			rested = 0.5f;
		}

		bool clear = spotted && soldier.SeesTarget && soldier.ShotIsClear( target, point );
		if ( clear ) soldier.SinceInScope = 0;
		else
		{
			soldier.TakingAim = false;
			if ( soldier.SinceInScope > GivesUp && soldier.SinceMoved > Settles )
			{
				soldier.SinceMoved = 0;
				if ( soldier.VantagePoint( point - Vector3.Up * 40f ) is { } better )
				{
					moving = true;
					walking = 0;
					started = 0;
					soldier.Movement?.MoveTo( better, 16f, soldier.RunSpeed );
					return TaskResult.Running;
				}
			}
		}
		bool facing = soldier.TurnToward( point, 8f );
		if ( !clear || !facing || !soldier.Scoping || rested > 0 ) { soldier.TakingAim = false; return TaskResult.Running; }

		if ( !soldier.TakingAim )
		{
			soldier.TakingAim = true;
			aiming = 0;
			held = point;
		}
		// His aim trails them by a tenth of a second: somebody running across is missed
		held = Vector3.Lerp( held, point, MathF.Min( 1f, Time.Delta * 10f ) );
		if ( aiming < MathF.Max( 0.3f, SoldierSettings.SniperAim ) ) return TaskResult.Running;
		soldier.Snipe( target, held );
		soldier.TakingAim = false;
		rested = Game.Random.Float( 1.8f, 3f );
		return TaskResult.Running;
	}
}
