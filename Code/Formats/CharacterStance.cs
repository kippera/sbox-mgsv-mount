using System;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// The box a character takes up standing in one clip (its idle), engine-neutral, s&amp;box space (inches): the skin's
	/// extent over the clip's frames, as the model plays it (the root in place, as baked). Only the body counts: batches the
	/// default outfit draws with a solid surface (all default batches when none is solid), so glows, smoke cards and other
	/// outfits' parts don't widen it. Never below the floor.
	/// <para>
	/// The model's own bounds (draw bounds) hold every bone of every baked clip, so they cover an attack's reach, a hover's
	/// sway or a walk's stride and sit off the body; a collider sized from them is far too big and off centre. This is the
	/// box for the collider and for where the body is (its front, its eye, its top).
	/// </para>
	/// </summary>
	public static class CharacterStance
	{
		/// <summary>Frames sampled across the clip (its first and last included).</summary>
		public const int Samples = 8;

		/// <summary>
		/// The skin's box over <paramref name="clip"/> (null: the bind pose), every <paramref name="stride"/>th vertex at
		/// <see cref="Samples"/> frames. False when the character has no skin to measure.
		/// </summary>
		public static bool TryBox( CharacterGeometry geometry, AnimationClip clip, out Vector3 min, out Vector3 max, int stride = 2 )
		{
			min = new Vector3( float.MaxValue );
			max = new Vector3( float.MinValue );
			if ( geometry == null || geometry.IsEmpty ) return false;
			bool anySolid = false;
			foreach ( var batch in geometry.Batches )
				anySolid |= batch.DrawnByDefault && batch.Mesh.Surface != null && batch.Mesh.Surface.Solid && batch.Mesh.Positions.Count > 0;

			BoneTransform[] model = null;
			CharacterPose pose = clip != null && clip.FrameCount > 0 ? new CharacterPose( geometry, clip, CharacterPose.RootMotion.InPlace ) : null;
			if ( pose != null && pose.MatchedBones == 0 ) pose = null;
			int frames = pose?.FrameCount ?? 1;
			int samples = Math.Min( Samples, frames );
			bool any = false;
			for ( int s = 0; s < samples; s++ )
			{
				int frame = samples > 1 ? (int)Math.Round( s * ( frames - 1 ) / (double)( samples - 1 ) ) : 0;
				model = pose != null ? pose.Model( frame ) : CharacterPose.ToModel( geometry, CharacterPose.BindLocals( geometry ) );
				foreach ( var batch in geometry.Batches )
				{
					if ( !batch.DrawnByDefault ) continue;
					if ( anySolid && ( batch.Mesh.Surface == null || !batch.Mesh.Surface.Solid ) ) continue;
					var positions = batch.Mesh.Positions;
					for ( int v = 0; v < positions.Count; v += Math.Max( stride, 1 ) )
					{
						var p = Skinned( geometry, batch, model, positions[v], v );
						min = Vector3.Min( min, p );
						max = Vector3.Max( max, p );
						any = true;
					}
				}
			}
			if ( !any ) return false;
			min.Z = Math.Max( min.Z, 0f );
			max.Z = Math.Max( max.Z, min.Z + 1f );
			return true;
		}

		/// <summary>One vertex moved by its four weights (linear blend skinning, as <see cref="CharacterPose.Skin"/>).</summary>
		public static Vector3 Skinned( CharacterGeometry geometry, CharacterBatch batch, BoneTransform[] model, Vector3 p, int v )
		{
			Vector3 sum = Vector3.Zero;
			float total = 0;
			for ( int k = 0; k < 4; k++ )
			{
				float w = batch.Weights[v * 4 + k];
				if ( w <= 0 ) continue;
				int bone = batch.Bones[v * 4 + k];
				if ( bone < 0 || bone >= model.Length ) continue;
				sum += model[bone].Apply( p - geometry.Bones[bone].Position ) * w;
				total += w;
			}
			return total > 0 ? sum / total : p;
		}
	}
}
