using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// Being hurt (host): a boss is hit on the boxes on its bones, and each part's ragdoll switch passes the hit here
/// (<see cref="CharacterRagdollSwitch.Hurt"/>) instead of dropping the part.
/// <list type="bullet">
/// <item>Gluttony and Aerial have the game's life (<see cref="SurviveVitals"/>, at survive_npc_level) and defence 3000;
/// a hit is scaled by <see cref="SurviveHurt"/>, weak where it lands on a weak point (<see cref="SurviveHitboxes.WeakAt"/>:
/// Gluttony's head, Aerial's four glowing quarters of its dome, very weak), and by survive_boss_damage
/// (<see cref="WandererSettings.BossDamage"/>, 4) so the fight is shorter. Aerial's films over them are left out.</item>
/// <item>At no life it dies: it stops attacking and moving, every part dissolves (the wanderers' effect, the only death
/// effect known) and drops as its ragdoll, pushed by the killing hit; a part with no ragdoll is removed after the effect.</item>
/// <item>The Lord of Dust, REX and the Shagohod have no life in the game: their hits do nothing.</item>
/// </list>
/// Health, life and death are synced from the host, so every machine agrees.
/// </summary>
public sealed partial class SurviveBoss
{
	/// <summary>Its kind in <see cref="SurviveVitals"/> ("gluttony", "aerial", "lordofdust" ...); empty: its parts drop at the first hit, as a statue's.</summary>
	[Property] public string VitalsId { get; set; }

	[Sync( SyncFlags.FromHost )] public float Health { get; set; }
	[Sync( SyncFlags.FromHost )] public float MaxHealth { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Dead { get; set; }

	/// <summary>Inches: a hit this close to a weak point counts (it lands on the bone boxes, which sit a little off the skin).</summary>
	const float WeakMargin = 8f;

	/// <summary>Seconds a dead part with no ragdoll stands dissolving before it is removed.</summary>
	const float RemoveAfter = 2f;

	SurviveVitals vitals;
	readonly List<CharacterRagdollSwitch> switches = new();
	TimeSince sinceDeath;

	/// <summary>Every machine, as it starts: listens to its parts' hits; the host sets its life.</summary>
	void StartDamage()
	{
		vitals = SurviveVitals.Get( VitalsId );
		if ( vitals is null ) return;
		foreach ( var part in Parts )
		{
			if ( !part.IsValid() || part.GetComponent<CharacterRagdollSwitch>() is not { } swap || switches.Contains( swap ) ) continue;
			swap.Hurt += OnPartHurt;
			switches.Add( swap );
		}
		if ( !IsProxy && vitals.Killable ) MaxHealth = Health = vitals.LifeAt( WandererSettings.Level );
	}

	protected override void OnDestroy()
	{
		foreach ( var swap in switches )
			if ( swap.IsValid() ) swap.Hurt -= OnPartHurt;
		switches.Clear();
		base.OnDestroy();
	}

	/// <summary>Host: a hit on one of its parts.</summary>
	void OnPartHurt( CharacterRagdollSwitch part, DamageInfo info )
	{
		if ( IsProxy || Dead || vitals is not { Killable: true } kind || info is null ) return;
		var tags = info.Tags;
		bool blast = tags is not null && tags.Has( "explosion" );
		var weak = blast ? null : SurviveHitboxes.WeakAt( part.Renderer, info.Position, WeakMargin );
		float amount = info.Damage * SurviveHurt.Scale( kind, tags, weak ) * MathF.Max( 0f, WandererSettings.BossDamage );
		if ( !( amount > 0 ) ) return;
		Health = MathF.Max( 0f, Health - amount );
		if ( SoldierSettings.Debug )
			DebugOverlay.Text( info.Position, $"-{amount:0}{( weak is not null ? $" ({weak.Name})" : "" )}\n{Health:0} / {MaxHealth:0}", 14f, TextFlag.Center, weak is not null ? Color.Yellow : Color.White, 1f, false );
		if ( Health < 1f ) Die( info );
	}

	/// <summary>Host: out of life. It stops, dissolves, and each part drops as its ragdoll (or goes after the effect).</summary>
	void Die( DamageInfo killing )
	{
		Dead = true;
		sinceDeath = 0;
		attack = null;
		attackTarget = null;
		Action = null;
		if ( mover.IsValid() ) mover.Enabled = false;
		if ( flyer.IsValid() ) flyer.Enabled = false;
		if ( chain.IsValid() ) chain.Enabled = false;

		bool standing = false;
		foreach ( var part in Parts )
		{
			if ( !part.IsValid() ) continue;
			var centre = part.WorldTransform.PointToWorld( CharacterStances.Of( part.Model ).Center );
			SurviveEffects.Broadcast( SurviveEffects.WandererDissolve, centre, Rotation.FromYaw( part.WorldRotation.Yaw() ) );
			var swap = part.GetComponent<CharacterRagdollSwitch>();
			bool struck = killing.Position.Distance( centre ) < part.Model.Bounds.Size.Length;
			var body = swap.IsValid() ? swap.Spawn( killing.Position, struck ? killing.Impulse ?? Vector3.Zero : Vector3.Zero ) : null;
			if ( !body.IsValid() ) { standing = true; continue; }
			if ( part.GameObject != GameObject ) part.GameObject.Destroy();
			else part.Enabled = false;
		}
		// Every part is down: the boss goes too (a part left standing goes after the effect, UpdateDead)
		if ( !standing ) GameObject.Destroy();
	}

	/// <summary>Host, dead: what still stands is removed once its dissolve has played.</summary>
	void UpdateDead()
	{
		if ( sinceDeath > RemoveAfter ) GameObject.Destroy();
	}
}
