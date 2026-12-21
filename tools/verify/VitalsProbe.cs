using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FoxEngine.Formats;

/// <summary>
/// Survive's creature health and weak points (SurviveVitals, SurviveWeakPoints, SurviveSac), built as the mount builds
/// them. Enabled with VITALS=1 (GAME=survive).
///   VITALS=1          every Survive character with vitals: its kind, life at level 1 and 99, defence per part, the hit
///                     areas from its ragdoll (count per part; none for one with no weak point), and every weak point: bone (and whether the model has
///                     it), centre and size in the bone's space, multiplier, source, and how many of the model's
///                     vertices lie inside it (a weak point with none is off the body). The Bomber's head sac split
///                     (SurviveSac): which meshes went into the "head sac" body group, their triangles and bounds
///   VITALS_FILTER=t   only recipes whose id contains t
/// Fails on a weak point whose bone is missing or that holds no vertex, a wanderer with no weak point, a Bomber whose
/// sac didn't split, and a killable kind whose life doesn't scale to 3.94x / 5.9x at level 99.
/// </summary>
public static class VitalsProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "VITALS" ) != "1" || game != "survive" ) return 0;
		var packages = PackageScanner.Build( index, null, out _, ( n, body ) => Parallel.For( 0, n, body ) );
		var variations = new FormVariationLibrary( index, packages );
		variations.EnsureLoaded();
		var content = FoxContent.FromName( game );
		var dressing = new TableDressing( index, packages, variations, new TextureLibrary( index, packages ), SoldierTables.Read( index, new List<string>(), content ), content );
		var catalog = CharacterCatalog.Build( index, packages, null, dressing, content );
		var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault(), dressing, null );
		var filter = Env( "VITALS_FILTER" );
		float S = FmdlCoordinates.Scale;
		int failures = 0, characters = 0, weakPoints = 0;
		var kinds = new HashSet<string>();

		foreach ( var vitals in SurviveVitals.All )
		{
			if ( !vitals.Killable ) continue;
			float l99 = vitals.LifeAt( 99 ) / vitals.Life, want = vitals.Zombie ? 3.94f : 5.9f;
			if ( Math.Abs( l99 - want ) > 0.001f ) { failures++; Console.WriteLine( $"{game}: vitals: ! {vitals.Id}: level 99 life x{l99}, want x{want}" ); }
		}

		foreach ( var recipe in catalog.Recipes )
		{
			if ( filter != null && recipe.Id.IndexOf( filter, StringComparison.OrdinalIgnoreCase ) < 0 ) continue;
			var vitals = SurviveVitals.Find( recipe );
			if ( vitals == null ) continue;
			void Fail( string why ) { failures++; Console.WriteLine( $"{game}: vitals: ! {recipe.Id}: {why}" ); }
			var geometry = builder.Build( recipe );
			if ( geometry.IsEmpty ) { Fail( "built empty" ); continue; }
			characters++;
			kinds.Add( vitals.Id );

			string life = vitals.Killable ? $"life {vitals.LifeAt( 1 ):0} at level 1, {vitals.LifeAt( 99 ):0} at 99{( vitals.Guess ? " (GUESS)" : "" )}" : "no life: can't be killed";
			string defence = string.Join( ", ", Enum.GetValues( typeof( SurviveBodyPart ) ).Cast<SurviveBodyPart>().Select( p => $"{p} {vitals.DefenseFor( p ):0}" ) );
			Console.WriteLine( $"{game}: vitals: {recipe.Id} \"{recipe.Title}\": {vitals.Id}, {life}; defence {defence}{( vitals.Metal ? "; metal" : "" )}; {vitals.Source}" );

			if ( vitals.Id == "bomber" )
			{
				var split = SurviveSac.Separate( geometry );
				if ( split == null ) Fail( "the head sac didn't split" );
				else
				{
					Console.WriteLine( $"{game}: vitals:     body group \"{SurviveSac.Group}\" (#{split.Group}): choices {string.Join( ", ", geometry.BodyGroups[split.Group].Choices.Select( c => c.Label ) )}; blast at {SurviveSac.BlastBone} ({( geometry.FindBone( SurviveSac.BlastBone ) >= 0 ? "found" : "MISSING" )})" );
					foreach ( var (from, to, triangles) in split.Batches )
					{
						var batch = geometry.Batches[to];
						var min = new Vector3( float.MaxValue );
						var max = new Vector3( float.MinValue );
						foreach ( var p in batch.Mesh.Positions ) { min = Vector3.Min( min, p ); max = Vector3.Max( max, p ); }
						Console.WriteLine( $"{game}: vitals:       mesh {from} -> {to}: {triangles} triangles ({geometry.Batches[from].Mesh.Indices.Count / 3} left){( batch.Mesh.Surface?.Emissive == true ? ", glowing" : "" )}, "
							+ $"{Metres( min.Z - geometry.GroundOffset )}-{Metres( max.Z - geometry.GroundOffset )} m above the waist, {Metres( max.Y - min.Y )} m wide" );
					}
				}
			}

			var volumes = SurviveWeakPoints.Build( geometry, vitals );
			if ( vitals.Boss ) Console.WriteLine( $"{game}: vitals:     a boss: hit on the boxes on its bones; weak points found by where a hit lands" );
			else if ( !volumes.Any( v => v.Bone >= 0 ) ) Console.WriteLine( $"{game}: vitals:     no weak point: no hitboxes, shot on its box as a whole" );
			else
			{
				var layout = CharacterRagdoll.Build( geometry );
				var parts = layout.Bodies.GroupBy( b => SurviveVitals.PartFor( b.Role ) ).Select( g => $"{SurviveVitals.TagFor( g.Key )} {g.Count()}" );
				Console.WriteLine( $"{game}: vitals:     hit areas from {layout.Bodies.Count} ragdoll bodies: {string.Join( ", ", parts )}{( layout.Bodies.Count < 2 ? " (TOO FEW: no hitboxes)" : "" )}" );
				if ( layout.Bodies.Count < 2 && vitals.Killable ) Fail( "no ragdoll layout to hit" );
			}

			if ( volumes.Count == 0 && vitals.CrystalsFromMesh ) Fail( "no weak point" );
			foreach ( var volume in volumes )
			{
				weakPoints++;
				bool found = volume.Bone >= 0;
				int inside = found ? Inside( geometry, volume ) : 0;
				var c = volume.Centre / S;
				var size = volume.Size / S;
				string shape = volume.Radius > 0 ? $"sphere r {volume.Radius / S:0.00} m" : $"box {size.X:0.00} x {size.Y:0.00} x {size.Z:0.00} m";
				Console.WriteLine( $"{game}: vitals:     {( volume.VeryWeak ? "very weak" : "weak" )} {volume.Name}: on {volume.WantedBone}{( found && volume.BoneName != volume.WantedBone ? $" ({volume.BoneName})" : "" )} {( found ? "found" : "MISSING" )}, "
					+ $"at ({c.X:0.000}, {c.Y:0.000}, {c.Z:0.000}) m from it (s&box axes), {shape}; {inside} vertices inside; {volume.Source}" );
				if ( !found ) Fail( $"{volume.Name}: bone {volume.WantedBone} missing" );
				else if ( inside == 0 ) Fail( $"{volume.Name}: no vertex of the model inside it" );
			}
		}
		Console.WriteLine( $"{game}: vitals: {characters} characters of {kinds.Count} kinds, {weakPoints} weak points, {failures} failures" );
		return failures;
	}

	static string Metres( float inches ) => ( inches / FmdlCoordinates.Scale ).ToString( "0.00" );

	/// <summary>Vertices of the model's default outfit in the bind pose inside the volume (grown by an inch).</summary>
	static int Inside( CharacterGeometry geometry, SurviveWeakVolume volume )
	{
		var origin = geometry.Bones[volume.Bone].Position;
		var min = origin + volume.Min - Vector3.One;
		var max = origin + volume.Max + Vector3.One;
		var centre = origin + volume.Centre;
		int count = 0;
		foreach ( var batch in geometry.Batches )
		{
			if ( !batch.DrawnByDefault ) continue;
			foreach ( var p in batch.Mesh.Positions )
				if ( volume.Radius > 0 ? Vector3.Distance( p, centre ) <= volume.Radius + 1 : p.X >= min.X && p.Y >= min.Y && p.Z >= min.Z && p.X <= max.X && p.Y <= max.Y && p.Z <= max.Z ) count++;
		}
		return count;
	}
}
