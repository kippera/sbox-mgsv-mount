using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A model part of a .parts file: a ModelDescription (the main model), ConnectModelDescription (a model hung on a
	/// connection point or bone of another part, e.g. a prop in the hand) or CoverModelDescription (a model drawn over
	/// another, e.g. a head cover).
	/// </summary>
	public sealed class PartsModel
	{
		/// <summary>The entity it was read from.</summary>
		public FoxDataEntity Entity;

		/// <summary>"ModelDescription", "ConnectModelDescription" or "CoverModelDescription".</summary>
		public string Kind;

		/// <summary>The part's name, e.g. "Body", "HeadCover", "Handcuffs"; null when unset.</summary>
		public string PartName;

		/// <summary>The .fmdl, e.g. "/Assets/tpp/chara/sna/Scenes/sna0_main0_def.fmdl"; null when unset or unnamed.</summary>
		public string ModelFile;

		/// <summary>The .fcnp: named connection points ("CNP_...") other parts and effects attach to.</summary>
		public string ConnectPointFile;

		/// <summary>The .frig the game animates the model with, e.g. "/Assets/tpp/rig/frig/human_finger.frig".</summary>
		public string GameRigFile;

		/// <summary>The .frdv: helper ("help") bones driven from the animated ones (twist bones and the like).</summary>
		public string HelpBoneFile;

		/// <summary>Lip-sync adjustment (.ladb in TPP, .lad in GZ).</summary>
		public string LipAdjustFile;

		/// <summary>Facial animation setup (.fsd).</summary>
		public string FacialSettingFile;

		/// <summary>Mesh names the game hides on this model ("invisibleMeshNames"), as stored.</summary>
		public readonly List<string> InvisibleMeshNames = new List<string>();

		/// <summary>
		/// For connected and cover models: what they attach to, for messages: the part they depend on (its partName or
		/// name, e.g. "Body"), then their "connectPointNames" map as "CNP_EYE" or "key=value"; null for a main model or
		/// when nothing is stored.
		/// </summary>
		public string ConnectDestination;

		/// <summary>The unnamed hash of <see cref="ModelFile"/> when the file stores only a hash nothing names; 0 otherwise.</summary>
		public ulong UnnamedModelHash;

		public override string ToString() => $"{Kind} {PartName}: {ModelFile ?? (UnnamedModelHash != 0 ? "0x" + UnnamedModelHash.ToString( "x" ) : "(none)")}";
	}

	/// <summary>One file a .parts entity refers to.</summary>
	public sealed class PartsReference
	{
		/// <summary>Class of the entity holding the reference, e.g. "SimDescription".</summary>
		public string EntityClass;

		/// <summary>The entity's "partName" (e.g. "Sim_hair") or else its "name"; may be null.</summary>
		public string PartName;

		/// <summary>The property, e.g. "simFile".</summary>
		public string Property;

		/// <summary>The value as stored: its hash, and its text when known.</summary>
		public FoxDataString Value;

		/// <summary>The path, or null when only a hash nothing names is stored.</summary>
		public string Path => Value.Text;

		/// <summary>The file type without the dot ("fmdl", "sim", "1.ftexs"...), from everything after the first dot of the file name; null when the path is unknown or has none.</summary>
		public string Extension
		{
			get
			{
				var path = Value.Text;
				if ( string.IsNullOrEmpty( path ) ) return null;
				int slash = path.LastIndexOf( '/' );
				int dot = path.IndexOf( '.', slash + 1 );
				return dot < 0 ? null : path.Substring( dot + 1 ).ToLowerInvariant();
			}
		}

		public override string ToString() => $"{EntityClass}({PartName}).{Property} = {Value}";
	}

	/// <summary>
	/// What a .parts file says about a character or object: a DataSet (see <see cref="FoxDataSet"/>) of "descriptions",
	/// one per part. Seen in both games' character parts: ModelDescription (model, connection points, rig, helper bones,
	/// lip and face setup), ConnectModelDescription and CoverModelDescription (extra models), SimDescription (.sim cloth
	/// and hair simulation), ClothDescription (.clo/.fclo cloth with its settings), PhysicsDescription (.ph ragdoll
	/// physics), FoxTargetDescription (.tgt hit targets), EffectDescription (.vfx effects on bones or connection
	/// points), SoundDescription and FileResourceDescription.
	/// <para>
	/// A .parts names no form variations (.fv2/.fova) and usually only the body model: the game adds faces, heads and
	/// hair at run time from form variations and tables (see <see cref="CharacterRecipe"/>).
	/// </para>
	/// </summary>
	public sealed class PartsFile
	{
		/// <summary>The .parts file's own path, as given to <see cref="Read"/>.</summary>
		public string Path;

		/// <summary>Everything the file holds.</summary>
		public FoxDataSet Data;

		/// <summary>The model parts, in stored order (main models first is not guaranteed; see <see cref="MainModel"/>).</summary>
		public readonly List<PartsModel> Models = new List<PartsModel>();

		/// <summary>Every file reference of every entity, in stored order (empty values left out).</summary>
		public readonly List<PartsReference> References = new List<PartsReference>();

		/// <summary>The first plain ModelDescription (normally partName "Body"), or else the first model; null when there is none.</summary>
		public PartsModel MainModel
		{
			get
			{
				foreach ( var model in Models )
					if ( model.Kind == "ModelDescription" ) return model;
				return Models.Count > 0 ? Models[0] : null;
			}
		}

		/// <summary>The main model's rig (.frig), or the first rig any model names; null when none.</summary>
		public string Rig
		{
			get
			{
				if ( MainModel?.GameRigFile != null ) return MainModel.GameRigFile;
				foreach ( var model in Models )
					if ( model.GameRigFile != null ) return model.GameRigFile;
				return null;
			}
		}

		/// <summary>Every distinct resolved path of one type (e.g. "fmdl", "sim", "ph"), in stored order.</summary>
		public List<string> PathsOfType( string extension )
		{
			var list = new List<string>();
			foreach ( var reference in References )
				if ( string.Equals( reference.Extension, extension, StringComparison.OrdinalIgnoreCase ) && !list.Contains( reference.Path ) )
					list.Add( reference.Path );
			return list;
		}

		/// <summary>References whose hash nothing names (Ground Zeroes scrambles most of its path strings).</summary>
		public IEnumerable<PartsReference> Unnamed
		{
			get
			{
				foreach ( var reference in References )
					if ( !reference.Value.Resolved ) yield return reference;
			}
		}

		/// <summary>Reads a .parts file. <paramref name="names"/> (optional) names hashes the file's own string table lacks; see <see cref="FoxDataNames.AddKnownPaths"/>.</summary>
		public static PartsFile Read( string path, ReadOnlySpan<byte> data, FoxDataNames names = null )
		{
			return FromDataSet( path, FoxDataSet.Read( data, names ) );
		}

		/// <summary>Interprets an already-read DataSet as a .parts file.</summary>
		public static PartsFile FromDataSet( string path, FoxDataSet set )
		{
			var parts = new PartsFile { Path = path, Data = set };
			foreach ( var entity in set.Entities )
			{
				string partName = entity.GetString( "partName" ) ?? entity.Name;
				foreach ( var property in entity.Properties )
				{
					if ( property.Type != FoxDataType.FilePtr && property.Type != FoxDataType.Path ) continue;
					foreach ( FoxDataString value in property.Values )
					{
						if ( value.Hash == 0 || value.Text == "" ) continue;
						parts.References.Add( new PartsReference { EntityClass = entity.ClassName, PartName = partName, Property = property.Name, Value = value } );
					}
				}

				if ( entity.ClassName == "ModelDescription" || entity.ClassName == "ConnectModelDescription" || entity.ClassName == "CoverModelDescription" )
					parts.Models.Add( ReadModel( entity ) );
			}
			return parts;
		}

		static PartsModel ReadModel( FoxDataEntity entity )
		{
			var model = new PartsModel
			{
				Entity = entity,
				Kind = entity.ClassName,
				PartName = entity.GetString( "partName" ),
				ModelFile = entity.GetString( "modelFile" ),
				ConnectPointFile = entity.GetString( "connectPointFile" ),
				GameRigFile = entity.GetString( "gameRigFile" ),
				HelpBoneFile = entity.GetString( "helpBoneFile" ),
				LipAdjustFile = entity.GetString( "lipAdjustBinaryFile" ) ?? entity.GetString( "lipAdjustFile" ),
				FacialSettingFile = entity.GetString( "facialSettingFile" ),
			};
			model.InvisibleMeshNames.AddRange( entity.GetStrings( "invisibleMeshNames" ) );

			var file = entity.Get( "modelFile" );
			if ( model.ModelFile == null && file != null && file.Count > 0 && file.Values[0] is FoxDataString hashed && !hashed.Resolved )
				model.UnnamedModelHash = hashed.Hash;

			if ( entity.ClassName != "ModelDescription" )
			{
				// The part it depends on (a same-file entity link to the main model), then its connection points
				var destination = new List<string>();
				var depends = entity.Get( "depends" );
				if ( depends != null )
					foreach ( var value in depends.Values )
						if ( value is FoxDataEntityLink link )
						{
							string target = link.Handle != 0 && entity.DataSet.TryGetEntity( link.Handle, out var other ) ? other.GetString( "partName" ) ?? other.Name : null;
							target ??= link.NameInArchive.Text;
							if ( !string.IsNullOrEmpty( target ) ) destination.Add( target );
						}
				var points = entity.Get( "connectPointNames" );
				if ( points?.Keys != null )
					for ( int i = 0; i < points.Keys.Length; i++ )
					{
						string key = points.Keys[i].Text, value = (points.Values[i] as FoxDataString)?.Text;
						if ( !string.IsNullOrEmpty( key ) ) destination.Add( string.IsNullOrEmpty( value ) ? key : key + "=" + value );
					}
				model.ConnectDestination = destination.Count > 0 ? string.Join( " ", destination ) : null;
			}
			return model;
		}

		public override string ToString() => $"{Path}: {Models.Count} models, {References.Count} file references";
	}
}
