using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// One weak point of a built Survive model: a box (or a sphere when <see cref="Radius"/> is above 0) on a bone, in
	/// s&amp;box units relative to the bone's bind position (bind rotations are the identity, so the bone's space).
	/// </summary>
	public sealed class SurviveWeakVolume
	{
		public string Name;

		/// <summary>Index into <see cref="CharacterGeometry.Bones"/>, or -1 when the model has no such bone (it is then left out).</summary>
		public int Bone = -1;

		/// <summary>The bone's name in the built model ("SKL_004_HEAD", or "SKL_" plus its hash when the name isn't known).</summary>
		public string BoneName;

		/// <summary>The bone named by the table (Fox's name), for the probe.</summary>
		public string WantedBone;

		public Vector3 Min, Max;
		public float Radius;
		public bool VeryWeak;
		public string Source;

		public Vector3 Centre => ( Min + Max ) * 0.5f;
		public Vector3 Size => Max - Min;
	}

	/// <summary>
	/// Where a Survive creature's weak points are on its built model (<see cref="SurviveVitals"/>). A wanderer's are its
	/// glowing crystals and sacs: every emissive mesh (the game's constant-shader "cone" and "core" materials) at least
	/// <see cref="MinCrystal"/> across becomes a box round its triangles, on the bone most of it is skinned to, so each
	/// outfit gets its own (the Pack wanderer's head crystal is three times the plain one's, the armoured one has no back
	/// crystal). With no glowing mesh the table's places are used. Others (the Gecko, the bosses) use the table's.
	/// Engine-neutral: the loader turns them into hitboxes, the verify tool's VitalsProbe lists them.
	/// </summary>
	public static class SurviveWeakPoints
	{
		/// <summary>Metres: a glowing mesh smaller than this is a glint (Seth's eye), not a crystal.</summary>
		public const float MinCrystal = 0.04f;

		public static List<SurviveWeakVolume> Build( CharacterGeometry geometry, SurviveVitals vitals )
		{
			var volumes = new List<SurviveWeakVolume>();
			if ( geometry == null || vitals == null ) return volumes;
			if ( vitals.CrystalsFromMesh ) FromMesh( geometry, vitals, volumes );
			if ( volumes.Count == 0 )
				foreach ( var point in vitals.WeakPoints ) volumes.Add( FromTable( geometry, point ) );
			return volumes;
		}

		/// <summary>A table weak point on its bone, or with <see cref="SurviveWeakVolume.Bone"/> -1 when the model lacks the bone.</summary>
		public static SurviveWeakVolume FromTable( CharacterGeometry geometry, SurviveWeakPoint point )
		{
			int bone = geometry.FindBone( point.Bone );
			var centre = FmdlCoordinates.Position( point.Offset );
			var size = FmdlCoordinates.Direction( point.Size );
			size = Vector3.Abs( size ) * FmdlCoordinates.Scale;
			return new SurviveWeakVolume
			{
				Name = point.Name, Bone = bone, BoneName = bone >= 0 ? geometry.Bones[bone].Name : null, WantedBone = point.Bone,
				Min = centre - size * 0.5f, Max = centre + size * 0.5f, Radius = point.Radius * FmdlCoordinates.Scale,
				VeryWeak = point.VeryWeak, Source = point.Source,
			};
		}

		static void FromMesh( CharacterGeometry geometry, SurviveVitals vitals, List<SurviveWeakVolume> volumes )
		{
			int neck = geometry.FindBone( "SKL_003_NECK" );
			float neckHeight = neck >= 0 ? geometry.Bones[neck].Position.Z : float.MaxValue;
			string noun = vitals.Id == "bomber" ? "sac" : "crystal";
			var weights = new Dictionary<int, float>();
			// A Bomber split by SurviveSac: only its sac is weak (what glows elsewhere is scattered over its body)
			int sacGroup = geometry.BodyGroups.FindIndex( g => g.Name == SurviveSac.Group );
			for ( int b = 0; b < geometry.Batches.Count; b++ )
			{
				var batch = geometry.Batches[b];
				if ( batch.Mesh.Surface == null || !batch.Mesh.Surface.Emissive || batch.Mesh.Indices.Count < 3 ) continue;
				if ( sacGroup >= 0 && batch.BodyGroup != sacGroup ) continue;
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				weights.Clear();
				// Only the vertices its triangles use (a split batch keeps vertices it no longer draws)
				var seen = new HashSet<int>();
				foreach ( int index in batch.Mesh.Indices )
				{
					if ( !seen.Add( index ) ) continue;
					var p = batch.Mesh.Positions[index];
					min = Vector3.Min( min, p );
					max = Vector3.Max( max, p );
					for ( int k = 0; k < 4; k++ )
					{
						int bone = batch.Bones[index * 4 + k];
						weights[bone] = ( weights.TryGetValue( bone, out float w ) ? w : 0 ) + batch.Weights[index * 4 + k];
					}
				}
				var size = max - min;
				if ( Math.Max( size.X, Math.Max( size.Y, size.Z ) ) < MinCrystal * FmdlCoordinates.Scale ) continue;
				int strongest = -1;
				float most = 0;
				foreach ( var pair in weights )
					if ( pair.Value > most ) { most = pair.Value; strongest = pair.Key; }
				if ( strongest < 0 || strongest >= geometry.Bones.Count ) continue;
				var origin = geometry.Bones[strongest].Position;
				string where = ( min.Z + max.Z ) * 0.5f >= neckHeight ? "head" : "back";
				volumes.Add( new SurviveWeakVolume
				{
					Name = $"{where} {noun} (mesh {b})", Bone = strongest, BoneName = geometry.Bones[strongest].Name, WantedBone = geometry.Bones[strongest].Name,
					Min = min - origin, Max = max - origin, VeryWeak = true, Source = "glowing mesh",
				} );
			}
		}
	}
}
