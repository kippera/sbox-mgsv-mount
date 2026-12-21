using System;
using System.Collections.Generic;
using System.IO;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A place on an assembled weapon (s&amp;box space, inches, relative to the grip): a connection point of one of its parts.</summary>
	public sealed class WeaponPoint
	{
		/// <summary>The attachment name: the connection point's without "CNP_", lower case ("muzzle_flash", "eject", "left_hand").</summary>
		public string Name;

		/// <summary>The connection point as stored ("CNP_MUZZLE_FLASH").</summary>
		public string ConnectPoint;

		public Vector3 Position;
		public Quaternion Rotation = Quaternion.Identity;

		/// <summary>The part it belongs to.</summary>
		public WeaponSlot Slot;

		public override string ToString() => $"{Name} at {Position} ({Slot})";
	}

	/// <summary>An effect a weapon's .parts hangs on one of its connection points (EffectDescription).</summary>
	public sealed class WeaponEffect
	{
		/// <summary>The effect's part name ("MuzzleFlash", "EjectionSmoke", "FlashLight", "MuzzleFlashSup").</summary>
		public string Name;

		/// <summary>The .vfx ("/Assets/tpp/effect/vfx_data/muzzle/fx_tpp_mzf00_s0.vfx").</summary>
		public string Effect;

		/// <summary>The attachment it plays at (<see cref="WeaponPoint.Name"/>), or null when none was named or found.</summary>
		public string Point;

		public WeaponSlot Slot;

		public override string ToString() => $"{Name} = {Path.GetFileNameWithoutExtension( Effect ?? "" )} at {Point}";
	}

	/// <summary>One part of an assembled weapon: its model, where it was hung and what it draws.</summary>
	public sealed class WeaponPiece
	{
		public WeaponPartRef Part;

		/// <summary>The .fmdl drawn.</summary>
		public string Model;

		/// <summary>The package the model was read from (its textures are looked up next to it).</summary>
		public PackageInfo Package;

		public FmdlFile File;

		/// <summary>Where the part was hung: the attachment of an earlier part ("barrel" on the receiver), or null at the origin.</summary>
		public string HungOn;

		/// <summary>The part's frame in the weapon (s&amp;box space).</summary>
		public Vector3 Position;
		public Quaternion Rotation = Quaternion.Identity;

		/// <summary>Its connection points, by name, in the weapon's space.</summary>
		public readonly Dictionary<string, WeaponPoint> Points = new Dictionary<string, WeaponPoint>( StringComparer.Ordinal );

		/// <summary>The first and one past the last of its batches in <see cref="WeaponGeometry.Geometry"/>.</summary>
		public int FirstBatch, EndBatch;

		/// <summary>A machine gun's belt (<see cref="WeaponBelt"/>): each round's place, the box's end first; null for other pieces.</summary>
		public Vector3[] Chain;

		/// <summary>The variation dressing it by default (null when none).</summary>
		public FovaDefault Variation;

		public override string ToString() => $"{Part.Slot} {Path.GetFileNameWithoutExtension( Model ?? Part.Parts )}{( HungOn != null ? " on " + HungOn : "" )}";
	}

	/// <summary>An assembled weapon: one prop geometry of every part, the package of each batch, the attachments and effects.</summary>
	public sealed class WeaponGeometry
	{
		public WeaponRecipe Recipe;

		/// <summary>Every part's batches, placed, and the solid surface of them all.</summary>
		public readonly PropGeometry Geometry = new PropGeometry();

		/// <summary>The package each batch's textures are looked up next to (parallel to <see cref="PropGeometry.Batches"/>).</summary>
		public readonly List<PackageInfo> BatchPackages = new List<PackageInfo>();

		public readonly List<WeaponPiece> Pieces = new List<WeaponPiece>();

		/// <summary>
		/// The attachments, by name: every part's connection points, a later part's winning (a suppressor's muzzle flash over
		/// the barrel's), plus "muzzle" (where shots leave: the last muzzle flash point, else the under-barrel unit's), "grip"
		/// (the origin, the right hand).
		/// </summary>
		public readonly Dictionary<string, WeaponPoint> Points = new Dictionary<string, WeaponPoint>( StringComparer.Ordinal );

		public readonly List<WeaponEffect> Effects = new List<WeaponEffect>();

		/// <summary>The paint colours (material groups), each swapping textures of batches.</summary>
		public readonly List<CharacterMaterialGroup> Paints = new List<CharacterMaterialGroup>();

		/// <summary>What went wrong (parts missing, points not found); the weapon is still built from what was found.</summary>
		public readonly List<string> Problems = new List<string>();

		/// <summary>Built keeping each vertex's bone in its part (<see cref="PropBatch.Bones"/>), for a gun whose parts move (<see cref="GunRig"/>).</summary>
		public bool WithBones;

		public WeaponPoint Muzzle => Points.TryGetValue( "muzzle", out var point ) ? point : null;
	}

	/// <summary>
	/// Builds a weapon (<see cref="WeaponRecipe"/>) as one prop: each part's .parts names its model (.fmdl) and connection
	/// points (.fcnp); the receiver sits at the origin (the grip) and each other part hangs, by its own origin, on a
	/// connection point of a part before it:
	/// <list type="bullet">
	/// <item>barrel on CNP_BARREL, magazine on CNP_AMMO, stock on CNP_STOCK (the receiver's);</item>
	/// <item>muzzle device and suppressor on CNP_MUZZLE_OPTION (the barrel's, else the receiver's);</item>
	/// <item>first sight on CNP_SIGHT_RECEIVER, second on CNP_SIGHT_BARREL (falling back to CNP_RAIL);</item>
	/// <item>under-barrel launchers and shotguns on CNP_UNDER_BARREL, grips on CNP_SYSTEM_GRIP, flashlights on
	/// CNP_SYSTEM_LIGHT, lasers on CNP_SYSTEM_LASER.</item>
	/// </list>
	/// Each part wears its default variation (the paint the game gives it). Connection points sit on bones that carry
	/// positions only (weapon bones are never turned at rest). Engine-neutral and thread-safe.
	/// </summary>
	public static class WeaponAssembly
	{
		/// <summary>Where each slot hangs: connection points tried in order, on the newest part that has one.</summary>
		static string[] MountPoints( WeaponPartRef part )
		{
			string folder = WeaponCatalog.FolderOf( part.Parts );
			switch ( part.Slot )
			{
				case WeaponSlot.Barrel: return new[] { "CNP_BARREL" };
				case WeaponSlot.Magazine: return new[] { "CNP_AMMO" };
				case WeaponSlot.Stock: return new[] { "CNP_STOCK" };
				case WeaponSlot.Muzzle: return new[] { "CNP_MUZZLE_OPTION" };
				case WeaponSlot.MuzzleOption: return new[] { "CNP_MUZZLE_OPTION" };
				case WeaponSlot.Sight: return new[] { "CNP_SIGHT_RECEIVER", "CNP_RAIL", "CNP_SIGHT_BARREL" };
				case WeaponSlot.Sight2: return new[] { "CNP_SIGHT_BARREL", "CNP_RAIL", "CNP_SIGHT_RECEIVER" };
				case WeaponSlot.UnderBarrel: return folder == "grp" ? new[] { "CNP_SYSTEM_GRIP", "CNP_UNDER_BARREL" } : new[] { "CNP_UNDER_BARREL", "CNP_SYSTEM_GRIP" };
				case WeaponSlot.Option: return folder == "lsr" ? new[] { "CNP_SYSTEM_LASER", "CNP_SYSTEM_LIGHT" } : new[] { "CNP_SYSTEM_LIGHT", "CNP_SYSTEM_LASER" };
				default: return Array.Empty<string>();
			}
		}

		static ulong Group( string name ) => FmdlNames.Hash( name ) & 0xffffffffffffUL;

		/// <summary>
		/// The hidden mesh groups ("..._IV") the game shows on a part for what else is mounted (names found by their hashes):
		/// the receiver's top rail ("MESH_RAIL_SHORT_IV", or "MESH_RAIL_IV") under a sight, its extension along the barrel
		/// ("MESH_RAIL_LONG_IV") under a second sight, and the rail under the front ("MESH_RAIL_OPTION_IV") for a light,
		/// laser or grip. The rest stay hidden: dot reticles, a magazine's open state, spare shells, fire selectors.
		/// </summary>
		public static HashSet<ulong> ShownGroups( WeaponRecipe recipe )
		{
			var shown = new HashSet<ulong>();
			bool sight = false, sight2 = false, option = false;
			foreach ( var part in recipe.Parts )
			{
				sight |= part.Slot == WeaponSlot.Sight || part.Slot == WeaponSlot.Sight2;
				sight2 |= part.Slot == WeaponSlot.Sight2;
				option |= part.Slot == WeaponSlot.Option || part.Slot == WeaponSlot.UnderBarrel;
			}
			if ( sight ) { shown.Add( RailShort ); shown.Add( Rail ); }
			if ( sight2 ) shown.Add( RailLong );
			if ( option ) shown.Add( RailOption );
			return shown;
		}

		static readonly ulong Rail = Group( "MESH_RAIL_IV" ), RailShort = Group( "MESH_RAIL_SHORT_IV" ), RailLong = Group( "MESH_RAIL_LONG_IV" ),
			RailOption = Group( "MESH_RAIL_OPTION_IV" );

		/// <summary>The attachment name of a connection point: "CNP_MUZZLE_FLASH" → "muzzle_flash".</summary>
		public static string PointName( string connectPoint )
		{
			string name = connectPoint ?? "";
			if ( name.StartsWith( "CNP_", StringComparison.OrdinalIgnoreCase ) ) name = name.Substring( 4 );
			return name.ToLowerInvariant();
		}

		/// <summary>
		/// Builds <paramref name="recipe"/>. <paramref name="variations"/> (optional) dresses each part in its default
		/// variation and lets <paramref name="paints"/> (camo variations, applied over each part's camo-ready variation)
		/// become material groups. <paramref name="partsNames"/> names the hashed paths of Ground Zeroes' .parts (see
		/// <see cref="FoxDataNames.AddKnownPaths"/>). Never throws for missing or broken parts: they are left out and noted in
		/// <see cref="WeaponGeometry.Problems"/>.
		/// </summary>
		public static WeaponGeometry Build( WeaponRecipe recipe, PackageIndex packages, FmdlNames names, FormVariationLibrary variations = null,
			IReadOnlyList<(string Name, string Variation)> paints = null, FoxDataNames partsNames = null, bool withBones = false )
		{
			var weapon = new WeaponGeometry { Recipe = recipe, WithBones = withBones };
			foreach ( var part in recipe.Parts )
			{
				try
				{
					AddPart( weapon, part, packages, names, variations, partsNames );
				}
				catch ( Exception e ) when ( e is InvalidDataException || e is IOException || e is ArgumentException || e is IndexOutOfRangeException || e is InvalidCastException )
				{
					weapon.Problems.Add( $"{part}: {e.Message}" );
				}
			}
			// A machine gun's ammunition belt, which no .parts lists
			try
			{
				WeaponBelt.Add( weapon, packages, names );
			}
			catch ( Exception e ) when ( e is InvalidDataException || e is IOException || e is ArgumentException || e is IndexOutOfRangeException || e is InvalidCastException )
			{
				weapon.Problems.Add( $"belt: {e.Message}" );
			}
			Finish( weapon, recipe );
			if ( variations != null && paints != null ) AddPaints( weapon, variations, paints );
			return weapon;
		}

		static PackagedFile Find( PackageIndex packages, string package, string path )
		{
			if ( path == null ) return null;
			if ( package != null && packages.TryGet( package, path, out var inPackage ) ) return inPackage;
			return packages.TryGet( path, out var file ) ? file : null;
		}

		static void AddPart( WeaponGeometry weapon, WeaponPartRef part, PackageIndex packages, FmdlNames names, FormVariationLibrary variations, FoxDataNames partsNames )
		{
			// The model and its connection points: from the .parts, or the .fmdl itself (a few equips name one directly)
			string modelPath = null, pointsPath = null;
			PartsFile parts = null;
			if ( part.Parts != null && part.Parts.EndsWith( ".fmdl", StringComparison.OrdinalIgnoreCase ) )
			{
				modelPath = part.Parts;
				pointsPath = Path.ChangeExtension( part.Parts, ".fcnp" );
			}
			else
			{
				var partsFile = Find( packages, part.Package, part.Parts );
				if ( partsFile == null ) { weapon.Problems.Add( $"{part}: .parts not found" ); return; }
				parts = PartsFile.Read( part.Parts, packages.ReadMemory( partsFile ).Span, partsNames );
				var main = parts.MainModel;
				modelPath = main?.ModelFile;
				pointsPath = main?.ConnectPointFile;
				if ( modelPath == null ) { weapon.Problems.Add( $"{part}: no model in its .parts" ); return; }
			}
			var modelFile = Find( packages, part.Package, modelPath );
			if ( modelFile == null ) { weapon.Problems.Add( $"{part}: {modelPath} not found" ); return; }
			var model = FmdlFile.Read( packages.ReadMemory( modelFile ).Span, names );
			ConnectPointFile points = null;
			var pointsFile = Find( packages, part.Package, pointsPath );
			if ( pointsFile != null ) points = ConnectPointFile.Read( packages.ReadMemory( pointsFile ).Span );

			var piece = new WeaponPiece { Part = part, Model = modelPath, Package = modelFile.Package, File = model };

			// Where it hangs
			if ( weapon.Pieces.Count > 0 || part.Slot != WeaponSlot.Receiver )
			{
				WeaponPoint host = null;
				foreach ( var name in MountPoints( part ) )
				{
					string key = PointName( name );
					for ( int i = weapon.Pieces.Count - 1; i >= 0 && host == null; i-- )
						if ( weapon.Pieces[i].Points.TryGetValue( key, out var point ) ) host = point;
					if ( host != null ) break;
				}
				if ( host == null )
				{
					// A magazine inside a revolver's cylinder or a rocket inside its tube: the game doesn't show it either
					weapon.Problems.Add( $"{part}: nowhere to hang it ({string.Join( ", ", MountPoints( part ) )} not on any part); left out" );
					return;
				}
				piece.HungOn = $"{host.Name} ({host.Slot})";
				piece.Position = host.Position;
				piece.Rotation = host.Rotation;
			}

			// Its geometry, dressed and placed
			var geometry = PropBuilder.Build( model, ShownGroups( weapon.Recipe ), weapon.WithBones );
			if ( variations != null )
			{
				piece.Variation = part.DefaultVariation != null
					? variations.Describe( part.DefaultVariation, model, modelFile.Package )
					: variations.FindDefault( modelPath, model, modelFile.Package );
				PropBuilder.ApplyVariation( geometry, piece.Variation );
			}
			Place( geometry, piece.Position, piece.Rotation );

			piece.FirstBatch = weapon.Geometry.Batches.Count;
			foreach ( var batch in geometry.Batches )
			{
				weapon.Geometry.Batches.Add( batch );
				weapon.BatchPackages.Add( modelFile.Package );
			}
			piece.EndBatch = weapon.Geometry.Batches.Count;
			int first = weapon.Geometry.SolidPoints.Count;
			weapon.Geometry.SolidPoints.AddRange( geometry.SolidPoints );
			foreach ( int index in geometry.SolidIndices ) weapon.Geometry.SolidIndices.Add( first + index );
			weapon.Geometry.DrawnMeshes += geometry.DrawnMeshes;
			weapon.Geometry.HiddenMeshes += geometry.HiddenMeshes;
			weapon.Geometry.BrokenMeshes += geometry.BrokenMeshes;

			// Its connection points, in the weapon's space
			if ( points != null )
			{
				foreach ( var point in points.Points )
				{
					if ( point.Name == null ) continue;
					var (offset, rotation) = PointFrame( model, points, point );
					var world = new WeaponPoint
					{
						Name = PointName( point.Name ), ConnectPoint = point.Name, Slot = part.Slot,
						Position = piece.Position + Vector3.Transform( FmdlCoordinates.Position( offset ), piece.Rotation ),
						Rotation = Quaternion.Normalize( piece.Rotation * ToSbox( rotation ) ),
					};
					piece.Points[world.Name] = world;
				}
			}
			else if ( pointsPath != null && parts != null ) weapon.Problems.Add( $"{part}: {pointsPath} not found" );
			weapon.Pieces.Add( piece );

			// Its effects
			if ( parts != null )
			{
				foreach ( var entity in parts.Data.OfClass( "EffectDescription" ) )
				{
					string vfx = entity.GetString( "effectFileFromFilePtr" );
					if ( string.IsNullOrEmpty( vfx ) ) vfx = entity.GetString( "effectFileFromVfxFileLoader" );
					if ( string.IsNullOrEmpty( vfx ) ) continue;
					string at = null;
					foreach ( var cnp in entity.GetStrings( "connectDestinationCnpNames" ) ?? new List<string>() )
						if ( !string.IsNullOrEmpty( cnp ) ) { at = PointName( cnp ); break; }
					weapon.Effects.Add( new WeaponEffect { Name = entity.GetString( "partName" ), Effect = vfx, Point = at, Slot = part.Slot } );
				}
			}
		}

		/// <summary>
		/// A connection point's offset and turn in its model (Fox space): its translation from the bone it sits on (bones
		/// carry positions only), through any points named as its parents.
		/// </summary>
		static (Vector3 Offset, Quaternion Rotation) PointFrame( FmdlFile model, ConnectPointFile file, ConnectPoint point )
		{
			var offset = Vector3.Zero;
			var rotation = Quaternion.Identity;
			var at = point;
			for ( int depth = 0; at != null && depth < 16; depth++ )
			{
				offset = at.Translation + Vector3.Transform( offset, at.Rotation );
				rotation = Quaternion.Normalize( at.Rotation * rotation );
				if ( at.ParentHash == 0 ) break;
				var bone = model.Bones.Find( b => (uint)b.NameHash == at.ParentHash || ( at.Parent != null && b.Name == at.Parent ) );
				if ( bone != null )
				{
					offset += new Vector3( bone.WorldPosition.X, bone.WorldPosition.Y, bone.WorldPosition.Z );
					break;
				}
				var next = file.Find( at.ParentHash );
				at = next != null && next != at ? next : null;
			}
			return (offset, rotation);
		}

		/// <summary>A Fox Engine turn in s&amp;box space: the axes permute as positions do, (x, y, z) → (z, x, y).</summary>
		public static Quaternion ToSbox( Quaternion fox ) => new Quaternion( fox.Z, fox.X, fox.Y, fox.W );

		/// <summary>Moves a part's geometry into the weapon: turned by <paramref name="rotation"/>, then moved by <paramref name="position"/>.</summary>
		static void Place( PropGeometry geometry, Vector3 position, Quaternion rotation )
		{
			bool turned = !rotation.IsIdentity;
			if ( position == Vector3.Zero && !turned ) return;
			foreach ( var batch in geometry.Batches )
			{
				for ( int i = 0; i < batch.Positions.Count; i++ )
				{
					batch.Positions[i] = position + ( turned ? Vector3.Transform( batch.Positions[i], rotation ) : batch.Positions[i] );
					if ( !turned ) continue;
					batch.Normals[i] = Vector3.Transform( batch.Normals[i], rotation );
					var t = batch.Tangents[i];
					var turnedTangent = Vector3.Transform( new Vector3( t.X, t.Y, t.Z ), rotation );
					batch.Tangents[i] = new Vector4( turnedTangent, t.W );
				}
			}
			for ( int i = 0; i < geometry.SolidPoints.Count; i++ )
				geometry.SolidPoints[i] = position + ( turned ? Vector3.Transform( geometry.SolidPoints[i], rotation ) : geometry.SolidPoints[i] );
		}

		/// <summary>The bounds, the merged attachments, "muzzle" and "grip", and each effect's point checked.</summary>
		static void Finish( WeaponGeometry weapon, WeaponRecipe recipe )
		{
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			bool any = false;
			foreach ( var batch in weapon.Geometry.Batches )
				foreach ( var p in batch.Positions )
				{
					min = Vector3.Min( min, p );
					max = Vector3.Max( max, p );
					any = true;
				}
			weapon.Geometry.Min = any ? min : Vector3.Zero;
			weapon.Geometry.Max = any ? max : Vector3.Zero;

			foreach ( var piece in weapon.Pieces )
				foreach ( var pair in piece.Points ) weapon.Points[pair.Key] = pair.Value;

			// Where shots leave: the muzzle flash point of the last part that has one; else the front of the model
			WeaponPoint muzzle = null;
			foreach ( var piece in weapon.Pieces )
				if ( piece.Points.TryGetValue( "muzzle_flash", out var flash ) ) muzzle = flash;
			// A launcher built round an under-barrel unit fires from that
			if ( muzzle == null )
				foreach ( var piece in weapon.Pieces )
					if ( piece.Points.TryGetValue( "muzzle_flash_ub", out var flash ) ) muzzle = flash;
			if ( muzzle == null && any )
			{
				muzzle = new WeaponPoint { ConnectPoint = null, Slot = WeaponSlot.Receiver, Position = new Vector3( max.X, 0, ( min.Z + max.Z ) * 0.5f ) };
				// (a grenade or a mine has none to have)
				if ( recipe.Source?.StartsWith( "EQP_SWP_", StringComparison.Ordinal ) != true ) weapon.Problems.Add( "no CNP_MUZZLE_FLASH: muzzle at the front of the model" );
			}
			if ( muzzle != null ) weapon.Points["muzzle"] = new WeaponPoint { Name = "muzzle", ConnectPoint = muzzle.ConnectPoint, Position = muzzle.Position, Rotation = muzzle.Rotation, Slot = muzzle.Slot };
			if ( !weapon.Points.ContainsKey( "grip" ) ) weapon.Points["grip"] = new WeaponPoint { Name = "grip", Slot = WeaponSlot.Receiver };

			foreach ( var effect in weapon.Effects )
				if ( effect.Point != null && !weapon.Points.ContainsKey( effect.Point ) )
				{
					weapon.Problems.Add( $"effect {effect.Name}: point {effect.Point} not found" );
					effect.Point = null;
				}
		}

		/// <summary>
		/// The paint colours as material groups: on each part that has a camo-ready variation, that variation then the paint
		/// (which lays its pattern on the camo-ready materials' paint layer). Paints that change nothing are left out.
		/// </summary>
		static void AddPaints( WeaponGeometry weapon, FormVariationLibrary variations, IReadOnlyList<(string Name, string Variation)> paints )
		{
			// The camo-ready swaps once per piece
			var ready = new List<(WeaponPiece Piece, FovaDefault Camo)>();
			foreach ( var piece in weapon.Pieces )
			{
				if ( piece.Part.CamoVariation == null ) continue;
				var camo = variations.Describe( piece.Part.CamoVariation, piece.File, piece.Package );
				if ( camo != null ) ready.Add( (piece, camo) );
			}
			if ( ready.Count == 0 ) return;

			foreach ( var (name, variation) in paints )
			{
				var group = new CharacterMaterialGroup { Name = name };
				bool painted = false;
				foreach ( var (piece, camo) in ready )
				{
					var paint = variations.Describe( variation, piece.File, piece.Package );
					foreach ( var swap in Swaps( piece, camo ) ) group.Swaps.Add( swap );
					if ( paint == null ) continue;
					foreach ( var swap in Swaps( piece, paint ) ) { group.Swaps.Add( swap ); painted = true; }
				}
				if ( painted ) weapon.Paints.Add( group );
			}

			IEnumerable<(int, string, FtexSource)> Swaps( WeaponPiece piece, FovaDefault described )
			{
				foreach ( var texture in described.Textures )
				{
					if ( texture.Source == null || texture.Role == null ) continue;
					for ( int b = piece.FirstBatch; b < piece.EndBatch; b++ )
						if ( weapon.Geometry.Batches[b].Surface.Material == texture.Material ) yield return (b, texture.Role, texture.Source);
				}
			}
		}
	}
}
