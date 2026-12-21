using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FoxEngine.Formats;

/// <summary>
/// The Phantom Pain's animals as NPCs (ANIMALS=1, GAME=tpp): every animal profile (AnimalProfiles), the characters that
/// get it, each of its clips decoded (paces, rises, sound events) and its sounds resolved in the game's banks (Check).
///   ANIMALS_FOX2=1      instead: the game's own placements of its animals (radius, count, height per type; parameters)
///   ANIMALS_UNITS=set   instead (research): the set's archive's units against its characters' bones (rig-less sets);
///                       ANIMALS_GUESS=a,b hashes names; ANIMALS_FK=1 poses a few clips both ways (parent-relative, whole-body)
/// Returns the number of failures.
/// </summary>
public static class AnimalProbe
{
	static string Env( string name ) => Environment.GetEnvironmentVariable( name ) is { Length: > 0 } value ? value : null;

	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Env( "ANIMALS" ) != "1" || game != "tpp" ) return 0;
		var packages = PackageScanner.Build( index, null, out _, ( n, body ) => System.Threading.Tasks.Parallel.For( 0, n, body ) );
		byte[] Read( string path ) => packages.TryGet( path, out var p ) ? packages.Read( p ) : index.TryGet( path, out var l ) ? l.Read() : null;
		if ( Env( "ANIMALS_FOX2" ) == "1" ) { Fox2Census( packages ); return 0; }

		var variations = new FormVariationLibrary( index, packages );
		variations.EnsureLoaded();
		var content = FoxContent.FromName( game );
		var dressing = new TableDressing( index, packages, variations, new TextureLibrary( index, packages ), SoldierTables.Read( index, new List<string>(), content ), content );
		var catalog = CharacterCatalog.Build( index, packages, null, dressing, content );
		var builder = new CharacterBuilder( packages, variations, FmdlNames.CreateDefault(), dressing, null );

		if ( Env( "ANIMALS_UNITS" ) == null ) return Check( index, packages, catalog, builder, Read );

		if ( Env( "ANIMALS_UNITS" ) is { } wanted )
		{
			var set = MotionCatalog.Find( wanted );
			var recipe = catalog.Recipes.FirstOrDefault( r => MotionCatalog.SetFor( r, FoxGame.Tpp ) == set );
			if ( set == null || recipe == null ) { Console.WriteLine( $"tpp: animals: no set or character for {wanted}" ); return 1; }
			var geometry = builder.Build( recipe );
			Console.WriteLine( $"tpp: animals: {recipe.Id}: {geometry.Bones.Count} bones" );
			var byRig = new Dictionary<uint, string>();
			var byName = new Dictionary<uint, string>();
			foreach ( var bone in geometry.Bones )
			{
				byRig[MotionEvents.StrCode32( "RIG_" + bone.Name )] = bone.Name;
				byName[(uint)bone.NameHash] = bone.Name;
				Console.WriteLine( $"tpp: animals:   bone {bone.Name} parent {( bone.Parent >= 0 ? geometry.Bones[bone.Parent].Name : "-" )} at {bone.FoxPosition}" );
			}
			var file = MtarFile.Read( Read( set.Clips[0].Mtar ) );
			Console.WriteLine( $"tpp: animals: {set.Clips[0].Mtar}: flags 0x{file.Flags:x}, {file.UnitCount} units, {file.SegmentCount} segments, skeletons [{string.Join( ", ", file.Skeletons.Select( s => byName.TryGetValue( s, out var n ) ? n : s.ToString( "x8" ) ) )}]" );
			for ( int c = 0; c < file.Entries.Count; c++ )
			{
				var each = file.ReadClip( c );
				var loose = each.Units.Where( u => !byName.ContainsKey( u.NameHash ) ).Select( u => u.NameHash.ToString( "x8" ) );
				Console.WriteLine( $"tpp: animals: clip {c} {file.Entries[c].PathHash:x16}: {each.Units.Count} units, not bones: {string.Join( " ", loose )}" );
			}
			var clip = file.ReadClip( 0 );
			Console.WriteLine( $"tpp: animals: clip 0: {clip}" );
			foreach ( var unit in clip.Units )
			{
				string who = byRig.TryGetValue( unit.NameHash, out var r ) ? "RIG_" + r : byName.TryGetValue( unit.NameHash, out var n ) ? n : unit.NameHash.ToString( "x8" );
				Console.WriteLine( $"tpp: animals:   unit {who}: " + string.Join( ", ", unit.Layout.Segments.Select( ( s, i ) => $"{s.Type}#{s.Id}" + ( unit.Curves[i] == null ? "(none)" : "" ) ) ) );
			}
			foreach ( var guess in ( Env( "ANIMALS_GUESS" ) ?? "" ).Split( ',', StringSplitOptions.RemoveEmptyEntries ) )
				Console.WriteLine( $"tpp: animals: guess {guess}: {MotionEvents.StrCode32( guess ):x8} / {FmdlNames.Hash( guess ):x12}" );
			if ( Env( "ANIMALS_FK" ) != "1" ) return 0;
			// Forward kinematics both ways at a few frames of a few clips: where the feet, head and wing tips land
			var bones = geometry.Bones;
			var unitOf = new Dictionary<int, GaniUnit>();
			for ( int c = 0; c < file.Entries.Count; c++ )
			{
				var each = file.ReadClip( c );
				unitOf.Clear();
				for ( int b = 0; b < bones.Count; b++ )
				{
					var u = each.Units.FirstOrDefault( x => x.NameHash == (uint)bones[b].NameHash );
					if ( u != null ) unitOf[b] = u;
				}
				foreach ( bool local in new[] { true, false } )
					for ( int f = 0; f <= each.FrameCount; f += Math.Max( 1, each.FrameCount / 2 ) )
					{
						var rot = new System.Numerics.Quaternion[bones.Count];
						var pos = new System.Numerics.Vector3[bones.Count];
						for ( int b = 0; b < bones.Count; b++ )
						{
							int parent = bones[b].Parent;
							var pr = parent >= 0 ? rot[parent] : System.Numerics.Quaternion.Identity;
							var pp = parent >= 0 ? pos[parent] : System.Numerics.Vector3.Zero;
							var offset = parent >= 0 ? bones[b].FoxPosition - bones[parent].FoxPosition : bones[b].FoxPosition;
							rot[b] = pr;
							pos[b] = pp + System.Numerics.Vector3.Transform( offset, pr );
							if ( !unitOf.TryGetValue( b, out var u ) ) continue;
							var q = u.Curves.FirstOrDefault( k => k != null && k.IsRotation );
							var v = u.Curves.FirstOrDefault( k => k != null && !k.IsRotation );
							if ( q != null ) rot[b] = local ? System.Numerics.Quaternion.Normalize( pr * q.SampleRotation( f ) ) : q.SampleRotation( f );
							if ( v != null && parent < 0 ) pos[b] = v.SampleVector( f );
						}
						var ends = Enumerable.Range( 0, bones.Count ).Where( b => !bones.Any( o => o.Parent == b ) );
						Console.WriteLine( $"tpp: animals: clip #{c} f{f} {( local ? "local" : "world" )}: " + string.Join( "  ", ends.Select( b => $"{bones[b].Name.Replace( "SKL_", "" )} {pos[b].X:0.00},{pos[b].Y:0.00},{pos[b].Z:0.00}" ) ) );
					}
				if ( c >= 4 ) break;
			}
		}
		return 0;
	}

	/// <summary>The foot and rattle events SoundTppAnimal.lua sets up, by the motion event that posts them.</summary>
	static readonly Dictionary<string, string> AnimalEvents = new Dictionary<string, string>
	{
		["FOOT_GROUND_L"] = "sfx_m_Anml_Foot_Grd_L", ["FOOT_GROUND_R"] = "sfx_m_Anml_Foot_Grd_R",
		["ARM_GROUND_L"] = "sfx_m_Anml_Arm_Grd_L", ["ARM_GROUND_R"] = "sfx_m_Anml_Arm_Grd_R",
		["FOOT_LEAVE_L"] = "sfx_m_Anml_Foot_Lev_L", ["FOOT_LEAVE_R"] = "sfx_m_Anml_Foot_Lev_R",
		["ARM_LEAVE_L"] = "sfx_m_Anml_Arm_Lev_L", ["ARM_LEAVE_R"] = "sfx_m_Anml_Arm_Lev_R",
		["RATTLE_SUIT"] = "sfx_m_Anml_Rtl_Suit",
	};

	/// <summary>
	/// Every animal profile: the characters that get it, each of its clips decoded for the first of them (rig-less sets on
	/// rigs made from their clips: paired and unmatched units), its pace and rise, the sound events in it; each foot and
	/// rattle event through the profile's class on every ground and gait, and each clip's own Wwise events, resolved in
	/// the game's banks. A missing role, a clip that fails or drives nothing, or a sound that plays nothing fails.
	/// </summary>
	static int Check( FileIndex index, PackageIndex packages, CharacterCatalog catalog, CharacterBuilder builder, Func<string, byte[]> read )
	{
		int failures = 0;
		var library = SoundLibrary.Build( TppSounds.Sources( index ) );
		var player = new WwiseEventPlayer( library );
		var motions = new MotionLibrary( read, FoxGame.Tpp );
		foreach ( var profile in AnimalProfiles.All.Where( p => p.Set.StartsWith( "tpp_" ) ) )
		{
			var set = MotionCatalog.Find( profile.Set );
			var recipes = catalog.Recipes.Where( r => MotionCatalog.SetFor( r, FoxGame.Tpp ) == set ).ToList();
			Console.WriteLine( $"tpp: animals: {profile}" );
			Console.WriteLine( $"tpp: animals:   {recipes.Count} characters: {string.Join( ", ", recipes.Select( r => r.Title ).Take( 12 ) )}{( recipes.Count > 12 ? " ..." : "" )}" );
			if ( recipes.Count == 0 ) { failures++; Console.WriteLine( $"tpp: animals: ! no character gets {profile.Set}" ); continue; }
			var geometry = builder.Build( recipes[0] );
			var problems = new List<string>();
			var clips = motions.ClipsFor( set, geometry, problems );
			foreach ( var problem in problems ) { failures++; Console.WriteLine( $"tpp: animals: ! {recipes[0].Id}: {problem}" ); }
			var wwise = new HashSet<uint>();
			var animEvents = new SortedSet<string>();
			foreach ( var reference in MotionCatalog.Resolve( set ) )
			{
				var clip = clips.FirstOrDefault( c => c.Name == reference.Role );
				if ( clip == null ) { failures++; Console.WriteLine( $"tpp: animals: ! {reference.Role} ({reference.Name}) didn't decode" ); continue; }
				float speed = MotionLibrary.GroundSpeed( geometry, clip, out _ );
				float rise = Rise( geometry, clip );
				string pairing = "";
				if ( set.Rig == null )
				{
					var file = MtarFile.Read( read( reference.Mtar ) );
					int at = file.Entries.FindIndex( e => MtarFile.ClipKey( e.PathHash, false ) == reference.ClipKey( false ) );
					if ( at >= 0 )
					{
						SkeletonRig.For( file.ReadClip( at ), geometry.Bones, out int paired, out int unmatched );
						pairing = $", {paired} units paired by side or order, {unmatched} unmatched";
						if ( unmatched > 0 ) { failures++; pairing += " !"; }
					}
				}
				foreach ( var sound in clip.Sounds )
				{
					if ( sound.AnimEvent != null ) animEvents.Add( sound.AnimEvent );
					else if ( sound.WwiseEvent != 0 ) wwise.Add( sound.WwiseEvent );
				}
				Console.WriteLine( $"tpp: animals:   {reference.Role,-13} {reference.Name,-32} {clip.FrameCount,4} frames{( clip.Looping ? " loop" : "     " )}, {clip.Tracks.Count} bones, "
					+ $"{speed:0.00} m/s, rises {rise:0.00} m, root travels {clip.RootTravel.X:0.0},{clip.RootTravel.Y:0.0},{clip.RootTravel.Z:0.0} m, {clip.Sounds.Count} sounds{pairing}" );
			}
			// Feet and rattle through its class, on every ground and gait (rattles have no landing)
			if ( animEvents.Count > 0 ) Console.WriteLine( $"tpp: animals:   motion events: {string.Join( ", ", animEvents )}" );
			if ( profile.SoundClass != null )
				foreach ( var animEvent in animEvents.Where( AnimalEvents.ContainsKey ) )
				{
					int none = 0, total = 0;
					foreach ( var ground in new[] { "SOILA", "ROCKA", "GRASA", "GRAVA", "WOODA", "IRONA" } )
						foreach ( var pace in new[] { "Tr", "Cn", "Gp" } )
						{
							var switches = new WwiseSwitches().Set( "anml_type_switch", profile.SoundClass ).Set( "anml_foot_switch", ground + "_" + pace ).Set( "anml_suit_switch", pace );
							int plays = player.Resolve( WwiseBank.Fnv1Lower( AnimalEvents[animEvent] ), switches, new Random( 1 ) ).Count;
							total += plays;
							if ( plays == 0 ) none++;
						}
					bool leave = animEvent.Contains( "LEAVE" );
					Console.WriteLine( $"tpp: animals:   {AnimalEvents[animEvent]} as {profile.SoundClass}: {total} sounds over 18 grounds and gaits{( none > 0 ? $", {none} silent" : "" )}{( leave ? " (lifts: may be silent)" : "" )}" );
					if ( total == 0 && !leave ) { failures++; Console.WriteLine( $"tpp: animals: ! {AnimalEvents[animEvent]} plays nothing as {profile.SoundClass}" ); }
				}
			int known = wwise.Count( library.HasEvent ), playing = wwise.Count( id => player.Resolve( id, null, new Random( 1 ) ).Count > 0 );
			Console.WriteLine( $"tpp: animals:   own sound events: {wwise.Count}, {known} in the banks, {playing} play something" );
			if ( known < wwise.Count ) Console.WriteLine( $"tpp: animals:   (note) not in the banks: {string.Join( ", ", wwise.Where( id => !library.HasEvent( id ) ).Select( id => id.ToString( "x8" ) ) )}" );
		}
		// The hit effects MgsvAnimal broadcasts (TppCritterBird's vfxFiles: feathers for birds, blood for the rest)
		foreach ( var effect in new[] { "/Assets/tpp/effect/vfx_data/blood/fx_tpp_splbld01_s1LG.vfx", "/Assets/tpp/effect/vfx_data/blood/fx_tpp_splbrdwng01_s1.vfx" } )
		{
			byte[] bytes = null;
			try { bytes = read( effect ); } catch ( Exception ) { }
			Console.WriteLine( $"tpp: animals: hit effect {effect}: {( bytes is { Length: > 0 } ? $"{bytes.Length} bytes" : "! missing" )}" );
			if ( bytes is not { Length: > 0 } ) failures++;
		}
		Console.WriteLine( $"tpp: animals: {failures} failures" );
		return failures;
	}

	/// <summary>How far the root bone rises from the clip's first frame to its last, metres (a bird's take-off and landing).</summary>
	static float Rise( CharacterGeometry geometry, AnimationClip clip )
	{
		for ( int b = 0; b < geometry.Bones.Count; b++ )
			if ( geometry.Bones[b].Parent < 0 && clip.Tracks.TryGetValue( geometry.Bones[b].NameHash, out var track ) && track?.Positions is { Length: > 1 } positions )
				return positions[positions.Length - 1].Y - positions[0].Y;
		return 0;
	}

	/// <summary>A number property (float or any integer), NaN when missing.</summary>
	static float Number( FoxDataEntity entity, string name )
	{
		var value = entity.Get( name )?.First;
		return value is null or string ? float.NaN : Convert.ToSingle( value );
	}

	/// <summary>
	/// The game's own placements of its animals (every .fox2 with an animal game object): per type, how many locators,
	/// how many animals each holds and the radius they roam, the game object's total and realized counts, and the
	/// properties of its parameter entity.
	/// </summary>
	static void Fox2Census( PackageIndex packages )
	{
		var radii = new Dictionary<string, List<float>>();
		var heights = new Dictionary<string, List<float>>();
		var counts = new Dictionary<string, List<uint>>();
		var totals = new Dictionary<string, List<string>>();
		var parameters = new Dictionary<string, SortedSet<string>>();
		foreach ( var file in packages.WithExtension( "fox2" ) )
		{
			FoxDataSet set;
			try { set = FoxDataSet.Read( packages.Read( file ) ); }
			catch ( Exception e ) when ( e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException ) { continue; }
			foreach ( var entity in set.Entities )
			{
				string type = entity.GetString( "typeName" );
				if ( type == null || !( type.StartsWith( "TppGoat" ) || type.StartsWith( "TppNubian" ) || type.StartsWith( "TppZebra" ) || type.StartsWith( "TppWolf" )
					|| type.StartsWith( "TppJackal" ) || type.StartsWith( "TppBear" ) || type.StartsWith( "TppRat" ) || type.StartsWith( "TppBird" )
					|| type.StartsWith( "TppEagle" ) || type.StartsWith( "TppStork" ) || type.StartsWith( "TppCritter" ) || type.StartsWith( "TppAnimal" ) || type.Contains( "Horse" ) || type.Contains( "Donkey" ) || type.Contains( "Okapi" ) || type.Contains( "Dog" ) ) ) continue;
				var parameter = entity.GetEntity( "parameters" );
				if ( entity.ClassName == "GameObjectLocator" )
				{
					if ( parameter == null ) continue;
					if ( !parameters.TryGetValue( type + " locator", out var lp ) ) parameters[type + " locator"] = lp = new SortedSet<string>();
					foreach ( var property in parameter.StaticProperties )
						if ( property.Name is not ( "owner" or "name" or "dataSet" or "radius" or "count" or "height" ) && lp.Count < 6 ) lp.Add( property.ToString() );
					if ( !radii.TryGetValue( type, out var r ) ) radii[type] = r = new List<float>();
					if ( !counts.TryGetValue( type, out var c ) ) counts[type] = c = new List<uint>();
					r.Add( Number( parameter, "radius" ) );
					c.Add( (uint)Number( parameter, "count" ) );
					if ( !float.IsNaN( Number( parameter, "height" ) ) )
					{
						if ( !heights.TryGetValue( type, out var h ) ) heights[type] = h = new List<float>();
						h.Add( Number( parameter, "height" ) );
					}
					continue;
				}
				if ( !totals.TryGetValue( type, out var t ) ) totals[type] = t = new List<string>();
				t.Add( $"{entity.GetValue( "totalCount", 0u )}/{entity.GetValue( "realizedCount", 0u )}" );
				if ( parameter == null ) continue;
				if ( !parameters.TryGetValue( type, out var p ) ) parameters[type] = p = new SortedSet<string>();
				foreach ( var property in parameter.StaticProperties )
				{
					if ( property.Name is "owner" or "name" or "dataSet" ) continue;
					string value = property.ToString();
					p.Add( value.Length > 140 ? value.Substring( 0, 140 ) + "..." : value );
				}
			}
		}
		foreach ( var type in radii.Keys.Union( totals.Keys ).Union( parameters.Keys ).OrderBy( k => k ) )
		{
			if ( type.EndsWith( " locator" ) ) { foreach ( var line in parameters[type] ) Console.WriteLine( $"tpp: animals: fox2   {type} {line}" ); continue; }
			string roam = radii.TryGetValue( type, out var r ) && r.Count > 0
				? $"{r.Count} locators, radius {r.Where( float.IsFinite ).DefaultIfEmpty().Min():0}-{r.Where( float.IsFinite ).DefaultIfEmpty().Max():0} m (median {r.OrderBy( x => x ).ElementAt( r.Count / 2 ):0}), animals each {counts[type].Min()}-{counts[type].Max()}"
				: "no locators";
			if ( heights.TryGetValue( type, out var hs ) ) roam += $", flying height {hs.Min():0}-{hs.Max():0} m (median {hs.OrderBy( x => x ).ElementAt( hs.Count / 2 ):0})";
			string objects = totals.TryGetValue( type, out var t ) ? $"; game objects total/realized {string.Join( ", ", t.Distinct().Take( 8 ) )}" : "";
			Console.WriteLine( $"tpp: animals: fox2 {type}: {roam}{objects}" );
			if ( parameters.TryGetValue( type, out var p ) )
				foreach ( var line in p.Take( 40 ) ) Console.WriteLine( $"tpp: animals: fox2   {type} parameter {line}" );
		}
	}
}
