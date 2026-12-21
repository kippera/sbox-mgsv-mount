using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// Which meshes of one model another model already draws in the same place: a vehicle's interior (the Blackfoot's
	/// uth0_intr0) repeats its body's own cabin shell, panels and seat frames, and drawn twice they'd flicker. A mesh counts
	/// as drawn when most of its points lie within a few millimetres of the other model's points (both modelled in the
	/// same frame, as a vehicle's pieces are).
	/// </summary>
	public static class MeshOverlap
	{
		/// <summary>
		/// A test for meshes whose points lie, more than <paramref name="share"/> of them, within <paramref name="cell"/>
		/// metres of a point <paramref name="other"/> draws by default.
		/// </summary>
		public static Predicate<FmdlMesh> DrawnBy( FmdlFile other, float share = 0.5f, float cell = 0.005f )
		{
			var cells = new HashSet<(int, int, int)>();
			foreach ( var mesh in other.Meshes )
			{
				if ( mesh.Positions == null || !other.IsVisible( mesh, null ) ) continue;
				foreach ( var p in mesh.Positions ) cells.Add( Cell( p, cell ) );
			}
			return mesh =>
			{
				if ( mesh.Positions == null || mesh.Positions.Length == 0 ) return false;
				int near = 0;
				foreach ( var p in mesh.Positions )
					if ( Near( cells, Cell( p, cell ) ) ) near++;
				return near > share * mesh.Positions.Length;
			};
		}

		static (int, int, int) Cell( Vector3 p, float cell ) =>
			((int)MathF.Round( p.X / cell ), (int)MathF.Round( p.Y / cell ), (int)MathF.Round( p.Z / cell ));

		static bool Near( HashSet<(int, int, int)> cells, (int X, int Y, int Z) at )
		{
			for ( int dx = -1; dx <= 1; dx++ )
				for ( int dy = -1; dy <= 1; dy++ )
					for ( int dz = -1; dz <= 1; dz++ )
						if ( cells.Contains( (at.X + dx, at.Y + dy, at.Z + dz) ) ) return true;
			return false;
		}
	}
}
