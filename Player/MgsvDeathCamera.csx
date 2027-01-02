//
// The camera while you are dead as an MGSV character. Sandbox's observer circles the corpse's "pelvis" bone, which
// the Fox Engine skeleton doesn't have, so it would circle the middle of the map. When your corpse is such a body,
// this takes it out of the observer's sight (its DeathCameraTarget) and circles it the observer's way instead, and
// clears it away as Sandbox would: when you respawn, or after a minute.
//

/// <summary>On the local machine: the death camera for corpses without a "pelvis" bone.</summary>
public sealed class MgsvDeathCamera : Component
{
	const float CorpseLifetime = 60f;

	GameObject corpse;
	SkinnedModelRenderer corpseBody;
	TimeSince sinceDeath;
	Angles eyes;
	float distance;

	/// <summary>Makes this machine's death camera if there isn't one yet.</summary>
	public static void Ensure( Scene scene )
	{
		foreach ( var existing in scene.GetAllComponents<MgsvDeathCamera>() )
			if ( existing.IsValid() ) return;
		var go = scene.CreateObject( true );
		go.Name = "MGSV death camera";
		go.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		go.NetworkMode = NetworkMode.Never;
		go.AddComponent<MgsvDeathCamera>();
	}

	protected override void OnUpdate()
	{
		if ( Player.FindLocalPlayer().IsValid() )
		{
			// Back alive: the corpse goes, as Sandbox clears yours when you spawn
			if ( corpse.IsValid() ) corpse.Destroy();
			corpse = null;
			corpseBody = null;
			return;
		}
		if ( corpse.IsValid() )
		{
			if ( sinceDeath > CorpseLifetime ) corpse.Destroy();
			return;
		}
		TakeCorpse();
	}

	/// <summary>Our newest corpse, if it is a body the observer can't follow.</summary>
	void TakeCorpse()
	{
		// Your own head goes on it first: that finds a corpse by its target too
		MgsvHeadKeeper.LookNow( Scene );
		DeathCameraTarget newest = null;
		SkinnedModelRenderer newestBody = null;
		foreach ( var target in Scene.GetAllComponents<DeathCameraTarget>() )
		{
			if ( !target.IsValid() ) continue;
			if ( target.Connection != null && target.Connection != Connection.Local ) continue;
			var body = target.GetComponent<SkinnedModelRenderer>();
			if ( !body.IsValid() || body.Model == null ) continue;
			global::Transform pelvis = global::Transform.Zero;
			if ( body.TryGetBoneTransform( "pelvis", out pelvis ) ) continue;
			if ( newest != null && target.Created < newest.Created ) continue;
			newest = target;
			newestBody = body;
		}
		if ( newest == null ) return;

		corpse = newest.GameObject;
		corpseBody = newestBody;
		// Without its target the observer stops moving the camera; this one moves it
		newest.Destroy();
		sinceDeath = 0;
		eyes = Scene.Camera.WorldRotation.Angles();
		distance = 32f;
	}

	protected override void OnPreRender()
	{
		if ( !corpse.IsValid() || !corpseBody.IsValid() || Player.FindLocalPlayer().IsValid() ) return;
		var camera = Scene.Camera;
		if ( camera == null ) return;

		var look = eyes + Input.AnalogLook;
		look.pitch = Math.Clamp( look.pitch, -90f, 90f );
		look.roll = 0f;
		eyes = look;
		distance = MathX.Lerp( distance, 150f, MathF.Min( 1f, Time.Delta * 5f ) );

		var center = corpseBody.Bounds.Center + Vector3.Up * 10f;
		var wanted = center - eyes.Forward * distance;
		var trace = Scene.Trace.FromTo( center, wanted ).Radius( 1f ).WithoutTags( "ragdoll", "effect" ).Run();
		camera.WorldPosition = trace.EndPosition;
		camera.WorldRotation = eyes.ToRotation();
	}
}
