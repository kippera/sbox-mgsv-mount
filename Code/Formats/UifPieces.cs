using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	/// <summary>
	/// What of a .uif layout a UI texture draws (Resource.UifTextureLoader): the layout at rest, everything in it, or one
	/// node and what hangs from it, on a picture centred on the layout's origin at <see cref="PixelsPerUnit"/>.
	/// </summary>
	public static class UifPieces
	{
		/// <summary>Pixels a layout unit is drawn at: a 1080-line screen's (72 units high).</summary>
		public const float PixelsPerUnit = 15f;

		/// <summary>The furthest a picture reaches from the layout's origin, each way (layout units: a 16:9 screen is 64 each side).</summary>
		public const float MostUnits = 68f;

		/// <summary>
		/// The sprites to draw: the layout at rest (or faded in, when it shows nothing at rest), everything, or one node's
		/// own and its descendants' (hidden ones too). <paramref name="problem"/> says why nothing was picked.
		/// </summary>
		public static List<UifFile.Drawable> Pick( UifFile uif, uint? node, bool everything, out string problem )
		{
			problem = null;
			if ( node is null )
			{
				var rest = everything ? uif.Drawables( true, materialUv: true ) : uif.Drawables( false, materialUv: true );
				if ( rest.Count == 0 && !everything ) rest = uif.Drawables( true, materialUv: true );
				if ( rest.Count == 0 ) problem = "the layout draws nothing (text or nodes not read)";
				return rest;
			}
			var wanted = uif.Nodes.Where( n => n.Id < uif.Names.Length && uif.Names[n.Id] == node.Value ).Select( n => n.Id ).ToHashSet();
			if ( wanted.Count == 0 ) { problem = $"no node {node.Value:x8} in it"; return new List<UifFile.Drawable>(); }
			var parents = new Dictionary<int, int>();
			foreach ( var n in uif.Nodes ) parents[n.Id] = n.Parent;
			bool Under( int id )
			{
				// (a parent chain that loops back, as a few layouts' do, ends there)
				for ( int depth = 0; depth < 64; depth++ )
				{
					if ( wanted.Contains( id ) ) return true;
					if ( !parents.TryGetValue( id, out int parent ) || parent == id ) return false;
					id = parent;
				}
				return false;
			}
			var picked = uif.Drawables( true, materialUv: true ).Where( d => Under( d.Node.Id ) ).ToList();
			if ( picked.Count == 0 ) problem = $"node {node.Value:x8} draws nothing (a text node, or empty)";
			return picked;
		}

		/// <summary>True when every corner of the sprite is a finite number.</summary>
		public static bool Finite( UifFile.Drawable d )
		{
			for ( int k = 0; k < d.X.Length; k++ )
				if ( !float.IsFinite( d.X[k] ) || !float.IsFinite( d.Y[k] ) ) return false;
			return true;
		}

		/// <summary>
		/// The sprites drawn on a picture centred on the layout's origin, reaching as far as they do each way (plus a unit,
		/// at most <see cref="MostUnits"/>), at <see cref="PixelsPerUnit"/>; null when there is nothing to draw.
		/// </summary>
		public static byte[] Draw( List<UifFile.Drawable> drawables, Func<ulong, RasterTexture> texture, out int width, out int height )
		{
			width = height = 0;
			// A sprite with a corner that isn't a number (a damaged record) is left out; the rest still draw
			drawables = drawables.Where( Finite ).ToList();
			if ( drawables.Count == 0 || UifRaster.Bounds( drawables ) is not { } b ) return null;
			float halfX = MathF.Min( MathF.Max( MathF.Abs( b.L ), MathF.Abs( b.R ) ) + 1f, MostUnits );
			float halfY = MathF.Min( MathF.Max( MathF.Abs( b.B ), MathF.Abs( b.T ) ) + 1f, MostUnits );
			width = Math.Max( 2, (int)MathF.Ceiling( halfX * PixelsPerUnit ) * 2 );
			height = Math.Max( 2, (int)MathF.Ceiling( halfY * PixelsPerUnit ) * 2 );
			return UifRaster.Draw( drawables, width, height, 0f, 0f, PixelsPerUnit, texture );
		}
	}
}
