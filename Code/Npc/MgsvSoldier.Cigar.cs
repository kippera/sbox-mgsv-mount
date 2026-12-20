using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>
/// The cigarette in the smoking routine (every client, drawn locally): the game's soldiers have no cigarette model, so
/// this is the only smoke in its files, Snake's Phantom Cigar (/Assets/tpp/item/cig, 4.2 in long, centred on its
/// origin along X). It sits between his left index and middle fingers (the hand the clips bring to his mouth), across
/// them along the palm's normal, the filter end a little out of the palm side, from when he takes it from his lips in
/// the start clip (frame 360 of 635) through the loop to when he drops it in the end clip (frame 200 of 520). TPP only
/// (GZ has no routines). Bones by the game's hashed names: index finger joints 2 and 3, middle finger joint 2.
/// </summary>
public sealed partial class MgsvSoldier
{
	const string CigarModel = "mount://mgsvtpp/Assets/tpp/item/cig/Scenes/cig0_main0_def.vmdl";
	const string IndexJoint = "SKL_57a038fc8d2b", IndexTip = "SKL_a940d42c8c47", MiddleJoint = "SKL_15e4ba4bbe54";

	/// <summary>From the finger joints along the back of the hand to the cigar's centre, inches (the filter end out 1.2 in on the palm side).</summary>
	const float CigarOffset = 0.9f;

	const int CigarFromFrame = 360, CigarUntilFrame = 200;

	GameObject cigar;
	bool cigarFailed;

	/// <summary>True while the smoking routine has the cigarette in his hand.</summary>
	bool Smoking => oneShot switch
	{
		MotionRoles.RoutineSmokeStart => sinceAction * 60f >= CigarFromFrame,
		MotionRoles.RoutineSmoke => true,
		MotionRoles.RoutineSmokeEnd => sinceAction * 60f < CigarUntilFrame,
		_ => false,
	} && ActionPlaying;

	void UpdateCigar()
	{
		bool show = Smoking && !cigarFailed && Renderer.IsValid()
			&& Renderer.TryGetBoneTransform( IndexJoint, out var a ) && Renderer.TryGetBoneTransform( IndexTip, out var b )
			&& Renderer.TryGetBoneTransform( MiddleJoint, out var c ) && Place( a.Position, b.Position, c.Position );
		if ( !show && cigar.IsValid() ) cigar.Enabled = false;
	}

	bool Place( Vector3 index, Vector3 tip, Vector3 middle )
	{
		var along = ( tip - index ).Normal;
		var across = ( middle - index ).Normal;
		var back = Vector3.Cross( along, across ).Normal; // out of the back of the hand (the palm faces his mouth)
		if ( back.IsNearZeroLength ) return false;
		if ( !cigar.IsValid() )
		{
			var model = Model.Load( CigarModel );
			if ( model is null || model.IsError )
			{
				cigarFailed = true;
				return false;
			}
			cigar = new GameObject( GameObject, false, "mgsv_cigar" ) { NetworkMode = NetworkMode.Never };
			cigar.Flags |= GameObjectFlags.NotSaved;
			var renderer = cigar.AddComponent<ModelRenderer>();
			renderer.Model = model;
		}
		cigar.WorldPosition = ( index + middle ) * 0.5f + back * CigarOffset;
		cigar.WorldRotation = Rotation.LookAt( back, along );
		cigar.Enabled = true;
		return true;
	}
}
