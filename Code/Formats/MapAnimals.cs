using System;
using System.Collections.Generic;
using System.Linq;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>A herd, a pack or a flock of a level's, or one animal by itself, in s&amp;box space.</summary>
	public sealed class MapAnimals
	{
		public string Name;

		/// <summary>The game's kind ("TppGoat"), and its model as the catalogue of characters names it ("kkl0_main0_def_v00").</summary>
		public string Type, Model;

		/// <summary>The middle of where they live; for birds of where they fly, which may be in the air.</summary>
		public Vector3 Position;

		public int Count;

		/// <summary>Metres they roam from there (0 when the game doesn't say), and how high and low birds fly.</summary>
		public float Radius, Height;

		/// <summary>Where birds sit: perches first, then places on the ground.</summary>
		public List<Vector3> Seats = new List<Vector3>();

		public bool Flies => Type == "TppCritterBird" || Type == "TppEagle" || Type == "TppStork";

		static readonly HashSet<string> Types = new HashSet<string> { "TppGoat", "TppNubian", "TppZebra", "TppWolf", "TppJackal", "TppBear", "TppRat", "TppCritterBird", "TppEagle", "TppStork" };

		/// <summary>
		/// The animals of a DataSet: a GameObject says what a kind of them looks like (partsFile), a GameObjectLocator with the
		/// same typeName and groupId where some of them live, how many and how far they roam.
		/// </summary>
		/// <param name="set">The data set.</param>
		/// <param name="looks">What each kind looks like, for a set that doesn't say (<see cref="SurviveAnimals"/>).</param>
		public static IEnumerable<MapAnimals> Read( FoxDataSet set, IReadOnlyDictionary<string, string> looks = null )
		{
			var models = new Dictionary<(string, uint), string>();
			foreach ( var kind in set.OfClass( "GameObject" ) )
				if ( kind.GetString( "typeName" ) is { } type && Types.Contains( type ) && kind.GetEntity( "parameters" )?.GetString( "partsFile" ) is { Length: > 0 } parts )
					models[(type, kind.GetValue( "groupId", 0u ))] = System.IO.Path.GetFileNameWithoutExtension( parts ).ToLowerInvariant();
			foreach ( var locator in set.OfClass( "GameObjectLocator" ) )
			{
				if ( !(locator.GetString( "typeName" ) is { } type) || !models.TryGetValue( (type, locator.GetValue( "groupId", 0u )), out var model ) && ( looks == null || !looks.TryGetValue( type, out model ) ) ) continue;
				var at = MapPlacements.World( locator ).Translation;
				// Africa's birds are all at zero, for a script to move that says nothing of where
				if ( MathF.Abs( at.X ) < 0.01f && MathF.Abs( at.Z ) < 0.01f && at.Y < 14 ) continue;
				var parameters = locator.GetEntity( "parameters" );
				var animals = new MapAnimals
				{
					Name = locator.Name, Type = type, Model = model, Position = FmdlCoordinates.Position( at ),
					Count = Math.Max( (int)Number( parameters, "count" ), 1 ), Radius = Number( parameters, "radius" ), Height = Number( parameters, "height" ),
				};
				foreach ( var seats in new[] { "perchPoints", "grounds" } )
					if ( parameters?.Get( seats ) is { } points ) animals.Seats.AddRange( points.Values.OfType<Vector3>().Select( FmdlCoordinates.Position ) );
				yield return animals;
			}
		}

		static float Number( FoxDataEntity entity, string name ) => entity?.Get( name )?.First is { } value && !(value is string) ? Convert.ToSingle( value ) : 0;
	}
}
