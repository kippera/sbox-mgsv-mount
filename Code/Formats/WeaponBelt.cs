using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A belt-fed machine gun's ammunition belt. The game doesn't list it in the gun's .parts: it lays its 12-round belt
	/// model (<see cref="Model"/>, a chain of 12 bones 13.7 mm apart, rounds pointing forward) from the ammo box's
	/// CNP_BANDOLIER_AMMO to the feed tray's CNP_BANDOLIER_BODY. Both points face the way the belt runs (the chain's −Y):
	/// up out of the box, then across through the receiver. Here the chain is bent along a smooth curve between them,
	/// its last round at the feed tray and any rounds left over sunk into the box. Every machine gun has both points
	/// (mg01, mg02, mg03: 27 weapons); nothing else has either.
	/// </summary>
	public static class WeaponBelt
	{
		/// <summary>The belt (in col_common_tpp.fpk); bu11_bltl0_def beside it is one link, the casing a shot throws out.</summary>
		public const string Model = "/Assets/tpp/weapon/bul/Scenes/bu11_main0_def.fmdl";

		/// <summary>
		/// Adds the belt to <paramref name="weapon"/> as a magazine piece (it goes with the box) when the weapon has both
		/// belt points. Notes in <see cref="WeaponGeometry.Problems"/> when the belt's model can't be read.
		/// </summary>
		public static void Add( WeaponGeometry weapon, PackageIndex packages, FmdlNames names )
		{
			WeaponPoint body = null, ammo = null;
			foreach ( var piece in weapon.Pieces )
			{
				if ( piece.Points.TryGetValue( "bandolier_body", out var b ) ) body = b;
				if ( piece.Points.TryGetValue( "bandolier_ammo", out var a ) ) ammo = a;
			}
			if ( body == null || ammo == null ) return;
			if ( !packages.TryGet( Model, out var file ) ) { weapon.Problems.Add( $"belt: {Model} not found" ); return; }
			var model = FmdlFile.Read( packages.ReadMemory( file ).Span, names );
			if ( model.Bones.Count < 2 ) { weapon.Problems.Add( "belt: its model has no chain" ); return; }
			var geometry = PropBuilder.Build( model, null, true );

			// The chain at rest: bone positions (s&box space) and the distance from the first along it
			int count = model.Bones.Count;
			var rest = new Vector3[count];
			var along = new float[count];
			for ( int b = 0; b < count; b++ )
			{
				var w = model.Bones[b].WorldPosition;
				rest[b] = FmdlCoordinates.Position( new Vector3( w.X, w.Y, w.Z ) );
				if ( b > 0 ) along[b] = along[b - 1] + Vector3.Distance( rest[b], rest[b - 1] );
			}

			// The way: a curve leaving the box along its point's run and reaching the feed tray along its point's
			var start = ammo.Position;
			var end = body.Position;
			var leaving = Vector3.Normalize( Vector3.Transform( -Vector3.UnitY, ammo.Rotation ) );
			var arriving = Vector3.Normalize( Vector3.Transform( -Vector3.UnitY, body.Rotation ) );
			float reach = Vector3.Distance( start, end );
			const int Steps = 64;
			var curve = new Vector3[Steps + 1];
			var length = new float[Steps + 1];
			for ( int i = 0; i <= Steps; i++ )
			{
				float t = i / (float)Steps, t2 = t * t, t3 = t2 * t;
				curve[i] = ( 2 * t3 - 3 * t2 + 1 ) * start + ( t3 - 2 * t2 + t ) * reach * leaving + ( -2 * t3 + 3 * t2 ) * end + ( t3 - t2 ) * reach * arriving;
				if ( i > 0 ) length[i] = length[i - 1] + Vector3.Distance( curve[i], curve[i - 1] );
			}
			float total = length[Steps];
			var forwardAtBox = Vector3.Transform( Vector3.UnitX, ammo.Rotation );
			var forwardAtFeed = Vector3.Transform( Vector3.UnitX, body.Rotation );

			// Each bone's place: the last at the feed tray, the rest back along the curve, then down into the box
			var placed = new Vector3[count];
			var turned = new Quaternion[count];
			for ( int b = 0; b < count; b++ )
			{
				float s = total - ( along[count - 1] - along[b] );
				Vector3 at, run;
				if ( s <= 0 )
				{
					at = start + leaving * s;
					run = leaving;
				}
				else
				{
					int i = 1;
					while ( i < Steps && length[i] < s ) i++;
					float f = ( s - length[i - 1] ) / Math.Max( length[i] - length[i - 1], 1e-6f );
					at = Vector3.Lerp( curve[i - 1], curve[i], f );
					run = Vector3.Normalize( curve[i] - curve[i - 1] );
				}
				var forward = Vector3.Lerp( forwardAtBox, forwardAtFeed, Math.Clamp( s / Math.Max( total, 1e-6f ), 0, 1 ) );
				forward = forward - run * Vector3.Dot( forward, run );
				forward = forward.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize( forward );
				// The chain's +X (rounds) forward, its −Y along the run, +Z across
				var y = -run;
				var z = Vector3.Cross( forward, y );
				placed[b] = at;
				turned[b] = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new Matrix4x4(
					forward.X, forward.Y, forward.Z, 0,
					y.X, y.Y, y.Z, 0,
					z.X, z.Y, z.Z, 0,
					0, 0, 0, 1 ) ) );
			}

			// Each vertex goes with its leading bone
			foreach ( var batch in geometry.Batches )
			{
				for ( int v = 0; v < batch.Positions.Count; v++ )
				{
					int b = batch.Bones != null && v < batch.Bones.Count ? Math.Clamp( batch.Bones[v], 0, count - 1 ) : 0;
					batch.Positions[v] = placed[b] + Vector3.Transform( batch.Positions[v] - rest[b], turned[b] );
					batch.Normals[v] = Vector3.Transform( batch.Normals[v], turned[b] );
					var t = batch.Tangents[v];
					batch.Tangents[v] = new Vector4( Vector3.Transform( new Vector3( t.X, t.Y, t.Z ), turned[b] ), t.W );
				}
				// Bent into place: each vertex keeps its round (first person hides the rounds fired and sways the rest)
				if ( weapon.WithBones ) { for ( int v = 0; v < batch.Bones.Count; v++ ) batch.Bones[v] = Math.Clamp( batch.Bones[v], 0, count - 1 ); }
				else { batch.Bones = null; batch.Groups = null; }
			}

			var belt = new WeaponPiece
			{
				Part = new WeaponPartRef { Slot = WeaponSlot.Magazine, Parts = Model },
				Model = Model, Package = file.Package, File = model, HungOn = $"{ammo.Name} ({ammo.Slot})", Chain = placed,
			};
			belt.FirstBatch = weapon.Geometry.Batches.Count;
			foreach ( var batch in geometry.Batches )
			{
				weapon.Geometry.Batches.Add( batch );
				weapon.BatchPackages.Add( file.Package );
			}
			belt.EndBatch = weapon.Geometry.Batches.Count;
			weapon.Geometry.DrawnMeshes += geometry.DrawnMeshes;
			weapon.Pieces.Add( belt );
		}
	}
}
