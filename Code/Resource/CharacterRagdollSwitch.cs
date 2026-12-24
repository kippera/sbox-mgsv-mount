namespace FoxEngine.Resource;

/// <summary>
/// On a standing, animated character (see <see cref="CharacterPrefab"/>): the first hit swaps it for its ragdoll. A new
/// object draws <see cref="RagdollModel"/> with <see cref="ModelPhysics"/>, starting from the pose the animation was in
/// (bones copied from the standing renderer, so it falls from where it stood), takes the hit's push, and the standing
/// object is destroyed. Damage arrives through the engine's <see cref="Component.IDamageable"/> hook, which the
/// sandbox's weapons and explosions call. The ragdoll keeps the standing renderer's body groups and material group.
/// </summary>
public sealed class CharacterRagdollSwitch : Component, Component.IDamageable
{
	/// <summary>The renderer playing the idle; its bones give the ragdoll its first pose.</summary>
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>The jointed version of the character's model ("&lt;model&gt;/ragdoll.vmdl"; for the person without a head,
	/// "&lt;model&gt;/headless.vmdl/ragdoll.vmdl").</summary>
	[Property] public Model RagdollModel { get; set; }

	/// <summary>Only <see cref="ToRagdoll"/> switches it, not hits: an NPC that handles its own damage calls that itself.</summary>
	[Property] public bool ManualOnly { get; set; }

	bool switched;

	/// <summary>
	/// Host: a hit on this part, passed on instead of dropping it, when anything listens (a Survive boss: it decides
	/// whether its parts drop, <see cref="Npc.SurviveBoss"/>). Set up on each machine as the listener starts; not saved.
	/// </summary>
	public event Action<CharacterRagdollSwitch, DamageInfo> Hurt;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || switched ) return;
		if ( Hurt is not null ) { Hurt( this, damage ); return; }
		if ( ManualOnly ) return;
		switched = true;
		ToRagdoll( damage.Position, damage.Impulse ?? Vector3.Zero );
	}

	/// <summary>Replaces this object with the ragdoll, pushed at <paramref name="at"/> by <paramref name="impulse"/> (zero for none).</summary>
	public void ToRagdoll( Vector3 at, Vector3 impulse )
	{
		if ( switched && ManualOnly ) return;
		switched = true;
		if ( Spawn( at, impulse ).IsValid() ) GameObject.Destroy();
	}

	/// <summary>
	/// The ragdoll in this object's pose, pushed at <paramref name="at"/> by <paramref name="impulse"/>, leaving this object
	/// as it is (an NPC's death removes it itself); null when there is no ragdoll model.
	/// </summary>
	public GameObject Spawn( Vector3 at, Vector3 impulse )
	{
		switched = true;
		if ( RagdollModel is null || RagdollModel.IsError || !Renderer.IsValid() ) return null;

		var go = new GameObject( true, GameObject.Name ) { NetworkMode = NetworkMode.Object };
		go.Tags.Add( "ragdoll" );
		go.WorldTransform = Renderer.WorldTransform;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = RagdollModel;
		renderer.UseAnimGraph = false;
		// The same outfit and look: the ragdoll model has the standing one's body and material groups
		renderer.BodyGroups = Renderer.BodyGroups;
		renderer.MaterialGroup = Renderer.MaterialGroup;

		var physics = go.AddComponent<ModelPhysics>();
		physics.Model = RagdollModel;
		physics.Renderer = renderer;
		physics.CopyBonesFrom( Renderer, true );

		if ( impulse.LengthSquared > 0 )
		{
			// The hit goes to the body nearest to where it landed
			var nearest = go.GetComponentsInChildren<Rigidbody>().Where( b => b.IsValid() ).MinBy( b => b.WorldPosition.DistanceSquared( at ) );
			nearest?.ApplyImpulseAt( at, impulse );
		}

		if ( Networking.IsActive ) go.NetworkSpawn();
		return go;
	}
}
