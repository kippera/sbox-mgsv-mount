using FoxEngine.Formats;

namespace FoxEngine.Resource;

/// <summary>
/// Where a Survive creature can be hit, and where it is weak (<see cref="SurviveVitals"/>, <see cref="SurviveWeakPoints"/>).
/// <list type="bullet">
/// <item>A wanderer or a creature that walks and has weak points gets model hitboxes, as the MGSV soldier does
/// (<see cref="SoldierHitboxes"/>): one per ragdoll capsule, tagged by part (<see cref="SurviveVitals.TagHead"/> and the
/// rest; the ordinary head also <see cref="SurviveVitals.TagWeak"/>), and a box per weak point tagged
/// <see cref="SurviveVitals.TagVeryWeak"/> (the glowing crystals and sacs, the Gecko's head). Flesh, or metal for the
/// armoured wanderers and the Gecko; the weak points are always flesh.</item>
/// <item>One with no weak point (the Spider, the Mimic, the Siren camera) gets none: it is shot on its box as a whole,
/// as before (the sandbox's guns pass a box tagged "playercontroller", and the buried Mimic is shot on its box shrunk to
/// the lure).</item>
/// <item>A boss (Gluttony, Aerial) is hit on the boxes on its bones (<see cref="CharacterBoneColliders"/>): it gets no
/// hitboxes, and its weak points are found by where a hit lands (<see cref="WeakAt"/>).</item>
/// </list>
/// Every machine builds the model, so every machine knows its weak points (<see cref="For"/>).
/// </summary>
internal static class SurviveHitboxes
{
	/// <summary>A built Survive model's weak points (bone names as the model has them), whether it has hitboxes, and the Bomber's sac.</summary>
	public sealed record Body( List<SurviveWeakVolume> Weak, bool Hitboxes, string SacBone, bool HasSac );

	static readonly Dictionary<string, Body> byModel = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>What this machine built for a model, or null.</summary>
	public static Body For( string modelPath )
	{
		if ( modelPath is null ) return null;
		lock ( byModel ) return byModel.GetValueOrDefault( modelPath );
	}

	/// <summary>Remembers the model's weak points and adds its hitboxes (not for a boss); called by <see cref="CharacterLoader"/>.</summary>
	public static void Add( ModelBuilder builder, CharacterGeometry geometry, CharacterRagdoll layout, SurviveVitals vitals, string path, Func<System.Numerics.Vector3, Vector3> toEngine )
	{
		var weak = SurviveWeakPoints.Build( geometry, vitals ).Where( v => v.Bone >= 0 ).ToList();
		int sac = geometry.FindBone( SurviveSac.BlastBone );
		bool hasSac = geometry.BodyGroups.Exists( g => g.Name == SurviveSac.Group );
		// Only with a weak point to hit: without one, hitboxes add nothing over the box (the defence is the same all over)
		bool hitboxes = !vitals.Boss && weak.Count > 0 && layout is not null && layout.Bodies.Count >= 2;
		lock ( byModel ) byModel[path] = new Body( weak, hitboxes, sac >= 0 ? geometry.Bones[sac].Name : null, hasSac );
		if ( !hitboxes ) return;

		var set = builder.AddHitboxSet( "default" );
		string surface = vitals.Metal ? SoldierHitboxes.Metal : SoldierHitboxes.Flesh;
		foreach ( var body in layout.Bodies )
		{
			var part = SurviveVitals.PartFor( body.Role );
			string bone = geometry.Bones[body.Bone].Name;
			var a = toEngine( body.A );
			var b = toEngine( body.B );
			var hitbox = a.Distance( b ) < 0.01f ? set.AddSphere( body.Role, bone, new Sphere( a, body.Radius ) ) : set.AddCapsule( body.Role, bone, new Capsule( a, b, body.Radius ) );
			hitbox.WithSurface( surface ).AddTag( SurviveVitals.TagFor( part ) );
			if ( part == SurviveBodyPart.Head ) hitbox.AddTag( SurviveVitals.TagWeak );
		}
		foreach ( var volume in weak )
		{
			var bounds = new BBox( toEngine( volume.Min ), toEngine( volume.Max ) );
			var hitbox = volume.Radius > 0 ? set.AddSphere( volume.Name, volume.BoneName, new Sphere( bounds.Center, volume.Radius ) ) : set.AddBox( volume.Name, volume.BoneName, bounds );
			hitbox.WithSurface( SoldierHitboxes.Flesh ).AddTag( volume.VeryWeak ? SurviveVitals.TagVeryWeak : SurviveVitals.TagWeak );
			// What it sits in: a head crystal counts as the head for its defence, the rest as the body
			hitbox.AddTag( volume.Name.StartsWith( "head", StringComparison.Ordinal ) ? SurviveVitals.TagHead : SurviveVitals.TagBody );
		}
	}

	/// <summary>
	/// The weak point of <paramref name="renderer"/>'s model that <paramref name="position"/> (a hit's, world space) lies
	/// in or within <paramref name="margin"/> inches of, as its bones stand now: the strongest such (very weak first), or null.
	/// </summary>
	public static SurviveWeakVolume WeakAt( SkinnedModelRenderer renderer, Vector3 position, float margin )
	{
		if ( !renderer.IsValid() || For( renderer.Model?.ResourcePath ) is not { Weak.Count: > 0 } body ) return null;
		SurviveWeakVolume best = null;
		foreach ( var volume in body.Weak )
		{
			if ( best is { VeryWeak: true } && !volume.VeryWeak ) continue;
			if ( !renderer.TryGetBoneTransform( volume.BoneName, out var bone ) ) continue;
			var local = bone.PointToLocal( position );
			var min = new Vector3( volume.Min.X, volume.Min.Y, volume.Min.Z );
			var max = new Vector3( volume.Max.X, volume.Max.Y, volume.Max.Z );
			bool inside = volume.Radius > 0
				? local.Distance( ( min + max ) * 0.5f ) <= volume.Radius + margin
				: local.x >= min.x - margin && local.y >= min.y - margin && local.z >= min.z - margin
					&& local.x <= max.x + margin && local.y <= max.y + margin && local.z <= max.z + margin;
			if ( inside ) best = volume;
		}
		return best;
	}
}
