// Layouts from kapuragu/FoxEngineTemplates (MIT): fv2.bt and fova.bt, and youarebritish/FoxLib (MIT):
// FoxLib/FormVariation/FormVariation.fs (read side only). Checked against both games' files; see FormVariationFile.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FoxEngine.Formats
{
	using System.Numerics;

	/// <summary>
	/// A texture swap: material instance <see cref="Material"/>'s texture slot <see cref="Role"/> gets another texture.
	/// Names are StrCode32: the low 32 bits of the fmdl's StrCode64 (<see cref="FormVariationFile.StrCode32"/>).
	/// </summary>
	public sealed class FovaTextureSwap
	{
		/// <summary>StrCode32 of the material instance name, e.g. "hrs4_main0_def_c00" (compare with the low 32 bits of <see cref="FmdlMaterialInstance.NameHash"/>).</summary>
		public uint Material;

		/// <summary>StrCode32 of the texture role, e.g. "Base_Tex_SRGB".</summary>
		public uint Role;

		/// <summary>TPP: the new .ftex's PathCode64, the same value an fmdl stores for its textures (its QAR hash). 0 when unset.</summary>
		public ulong TextureHash;

		/// <summary>
		/// GZ: the new texture's path as stored. In the PC release every one is scrambled ("/as/&lt;38 characters&gt;.ftex")
		/// and names no file the archives hold, so GZ swaps can't be resolved yet. Null in TPP.
		/// </summary>
		public string TexturePath;

		/// <summary>
		/// TPP: index into <see cref="FormVariationFile.MaterialParameters"/>, or -1. A swap with a parameter and no
		/// texture (<see cref="IsParameter"/>) sets a vector parameter instead: <see cref="Role"/> is then a parameter role.
		/// </summary>
		public int Parameter = -1;

		/// <summary>True when this sets a material vector parameter, not a texture.</summary>
		public bool IsParameter => TextureHash == 0 && TexturePath == null && Parameter >= 0;

		public override string ToString() => $"{Material:x8}.{Role:x8} = {( TexturePath ?? TextureHash.ToString( "x16" ) )}";
	}

	/// <summary>A model attached to the base model: by bone (<see cref="ConnectPoint"/> 0) or at a connection point ("CNP_...").</summary>
	public sealed class FovaAttachment
	{
		/// <summary>StrCode32 of the connection point name; 0 for a model bound to the base model's bones.</summary>
		public uint ConnectPoint;

		/// <summary>PathCode64 of the attached .fmdl, of its .frdv (rig) and .sim (cloth); 0 when unset.</summary>
		public ulong Model, Frdv, Sim;
	}

	/// <summary>
	/// One group of changes: mesh groups to hide or show, texture swaps and attachments. The fixed part of a file is
	/// one; each choice of a <see cref="FovaChoice"/> is another.
	/// </summary>
	public sealed class FovaChange
	{
		public readonly List<uint> HideMeshGroups = new List<uint>();
		public readonly List<uint> ShowMeshGroups = new List<uint>();
		public readonly List<FovaTextureSwap> Textures = new List<FovaTextureSwap>();
		public readonly List<FovaAttachment> Attachments = new List<FovaAttachment>();

		public bool IsEmpty => HideMeshGroups.Count == 0 && ShowMeshGroups.Count == 0 && Textures.Count == 0 && Attachments.Count == 0;
	}

	/// <summary>
	/// A set of alternatives (TPP "variable data", GZ entries): the game applies at most one of <see cref="Options"/>,
	/// picked at run time. <see cref="Kind"/> is the stored type byte. In TPP it says what picks the option
	/// (<see cref="FovaOutfit"/>): below 200 a look chosen at random per person (clothes 1-18, skin 100, eyes 110), 200
	/// and up a soldier's equipment, worn only when the game gives him that gear (200 cap, 201 helmet, 202 night-vision
	/// goggles, 203 gas mask, 205 throat cover, 210 chest rig, 211 body armour; checked by rendering each on the Soviet
	/// and PF bodies). <see cref="Flag"/> is the second byte (GZ: 1 = the mesh groups are shown, 0 = hidden; TPP: 2, or
	/// 3 on a few looks, meaning unknown; an option's mesh groups are shown, which the renders bear out).
	/// </summary>
	public sealed class FovaChoice
	{
		public int Kind;
		public int Flag;
		public readonly List<FovaChange> Options = new List<FovaChange>();
	}

	/// <summary>
	/// A form variation: changes to apply to a model to make one variant of it (texture swaps, mesh groups hidden or
	/// shown, attached models).
	/// <para>
	/// The Phantom Pain writes .fv2 ("FOV2win", version 1): a 40-byte header, the fixed changes (mesh group StrCode32s to
	/// hide, to show, texture swaps as parallel arrays of material StrCode32, role StrCode32, texture index and parameter
	/// index, 12-byte bone attachments and 20-byte connection point attachments, each naming files by index), a table of
	/// 16-byte "variable" entries whose alternatives hold the same kinds of change, a table of Vector4 material parameters
	/// and the external file table of PathCode64s that the indices point into.
	/// </para>
	/// <para>
	/// Ground Zeroes writes .fova ("FOVAwin"/"FOVAps3", version byte): a header (entries offset, entry count, 7) and
	/// entries of type, visibility, mesh group count, texture count, mesh group StrCode32s and texture swaps (material
	/// StrCode32, role StrCode32, a length-prefixed path).
	/// </para>
	/// Checked on every file: TPP's 1,827 .fv2 and GZ's 71 .fova parse, and 341 of 363 (TPP) and 39 of 39 (GZ) swapped
	/// material names and 369 of 374 / 54 of 57 mesh group names match a model's, which confirms StrCode32 = low 32 bits.
	/// </summary>
	public sealed class FormVariationFile
	{
		/// <summary>"FOV2" for .fv2 (TPP) or "FOVA" for .fova (GZ).</summary>
		public string Magic { get; private set; }

		/// <summary>Changes always applied.</summary>
		public FovaChange Fixed { get; } = new FovaChange();

		/// <summary>Sets of alternatives, one option of each applied.</summary>
		public List<FovaChoice> Choices { get; } = new List<FovaChoice>();

		/// <summary>TPP material parameters that texture swaps may refer to.</summary>
		public List<Vector4> MaterialParameters { get; } = new List<Vector4>();

		/// <summary>TPP: the external file table (PathCode64s).</summary>
		public List<ulong> Files { get; } = new List<ulong>();

		/// <summary>Every change, fixed first, then every option of every choice.</summary>
		public IEnumerable<FovaChange> AllChanges
		{
			get
			{
				yield return Fixed;
				foreach ( var choice in Choices )
					foreach ( var option in choice.Options ) yield return option;
			}
		}

		/// <summary>StrCode32 of a name: the low 32 bits of StrCode64 (<see cref="FmdlNames.Hash"/>).</summary>
		public static uint StrCode32( string text ) => (uint)FmdlNames.Hash( text );

		/// <summary>True when the data starts with "FOV2" or "FOVA".</summary>
		public static bool IsFormVariation( ReadOnlySpan<byte> data )
		{
			return data.Length >= 8 && data[0] == 'F' && data[1] == 'O' && data[2] == 'V' && ( data[3] == '2' || data[3] == 'A' );
		}

		/// <summary>Parses an .fv2 or .fova. Throws <see cref="InvalidDataException"/> on anything malformed.</summary>
		public static FormVariationFile Read( ReadOnlySpan<byte> data )
		{
			if ( !IsFormVariation( data ) ) throw new InvalidDataException( "Not a form variation" );
			var file = new FormVariationFile { Magic = Encoding.ASCII.GetString( data.Slice( 0, 4 ).ToArray() ) };
			if ( data[3] == '2' ) file.ReadFv2( data );
			else file.ReadFova( data );
			return file;
		}

		void ReadFv2( ReadOnlySpan<byte> data )
		{
			var r = new SpanReader( data, false );
			if ( data.Length < 40 ) throw new InvalidDataException( "Fv2 header is truncated" );
			int variableOffset = r.U16( 8 ), fileOffset = r.U16( 10 ), variableCount = r.U16( 12 ), fileCount = r.U16( 14 );
			int parameterOffset = r.I32( 16 ), parameterCount = r.I32( 20 );
			int hide = data[32], show = data[33], swaps = data[34], bones = data[36], cnps = data[37];

			// External files first: everything else refers into them
			for ( int i = 0; i < fileCount; i++ ) Files.Add( r.U64( fileOffset + i * 8 ) );
			if ( parameterCount < 0 || parameterCount > 0x10000 ) throw new InvalidDataException( "Fv2 parameter count is implausible" );
			for ( int i = 0; i < parameterCount; i++ )
			{
				int at = parameterOffset + i * 16;
				MaterialParameters.Add( new Vector4( r.F32( at ), r.F32( at + 4 ), r.F32( at + 8 ), r.F32( at + 12 ) ) );
			}

			int pos = 40;
			ReadFv2Change( ref r, ref pos, Fixed, hide, show, swaps, bones, cnps );

			for ( int i = 0; i < variableCount; i++ )
			{
				// Entry: type, flag, option count, mesh group count, texture swap count, 0, bone attachments, cnp attachments, 4 bytes, options offset
				int at = variableOffset + i * 16;
				r.Check( at, 16 );
				var choice = new FovaChoice { Kind = data[at], Flag = data[at + 1] };
				int options = data[at + 2], groups = data[at + 3], textures = data[at + 4], boneCount = data[at + 6], cnpCount = data[at + 7];
				int optionPos = r.I32( at + 12 );
				for ( int o = 0; o < options; o++ )
				{
					var change = new FovaChange();
					// An option names one list of mesh groups to show (seen in renders: each equipment option shows its gear)
					ReadFv2Change( ref r, ref optionPos, change, 0, groups, textures, boneCount, cnpCount );
					choice.Options.Add( change );
				}
				Choices.Add( choice );
			}
		}

		void ReadFv2Change( ref SpanReader r, ref int pos, FovaChange change, int hide, int show, int swaps, int bones, int cnps )
		{
			for ( int i = 0; i < hide; i++, pos += 4 ) change.HideMeshGroups.Add( r.U32( pos ) );
			for ( int i = 0; i < show; i++, pos += 4 ) change.ShowMeshGroups.Add( r.U32( pos ) );

			int materials = pos, roles = pos + swaps * 4, textures = pos + swaps * 8, parameters = pos + swaps * 10;
			for ( int i = 0; i < swaps; i++ )
			{
				int texture = r.I16( textures + i * 2 ), parameter = r.I16( parameters + i * 2 );
				uint material = r.U32( materials + i * 4 ), role = r.U32( roles + i * 4 );
				if ( material == 0 && role == 0 ) continue; // an option with fewer swaps than its entry's count pads with zeros
				change.Textures.Add( new FovaTextureSwap
				{
					Material = material,
					Role = role,
					TextureHash = FileAt( texture ),
					Parameter = parameter < 0 || parameter >= MaterialParameters.Count ? -1 : parameter,
				} );
			}
			pos += swaps * 12;

			for ( int i = 0; i < bones; i++, pos += 12 )
				change.Attachments.Add( new FovaAttachment { Model = FileAt( r.I16( pos ) ), Frdv = FileAt( r.I16( pos + 2 ) ), Sim = FileAt( r.I16( pos + 8 ) ) } );
			for ( int i = 0; i < cnps; i++, pos += 20 )
				change.Attachments.Add( new FovaAttachment { ConnectPoint = r.U32( pos ), Model = FileAt( r.I16( pos + 8 ) ), Frdv = FileAt( r.I16( pos + 10 ) ), Sim = FileAt( r.I16( pos + 16 ) ) } );
		}

		ulong FileAt( int index ) => index >= 0 && index < Files.Count ? Files[index] : 0;

		void ReadFova( ReadOnlySpan<byte> data )
		{
			bool big = data.Length >= 7 && data[4] == 'p' && data[5] == 's' && data[6] == '3';
			var r = new SpanReader( data, big );
			if ( data.Length < 20 ) throw new InvalidDataException( "Fova header is truncated" );
			int pos = r.I32( 8 ), count = r.I32( 12 );
			if ( count < 0 || count > 0x10000 ) throw new InvalidDataException( "Fova entry count is implausible" );

			for ( int i = 0; i < count; i++ )
			{
				r.Check( pos, 4 );
				var choice = new FovaChoice { Kind = data[pos], Flag = data[pos + 1] };
				int groups = data[pos + 2], textures = data[pos + 3];
				pos += 4;
				var change = new FovaChange();
				for ( int g = 0; g < groups; g++, pos += 4 )
					( choice.Flag != 0 ? change.ShowMeshGroups : change.HideMeshGroups ).Add( r.U32( pos ) );
				for ( int t = 0; t < textures; t++ )
				{
					var swap = new FovaTextureSwap { Material = r.U32( pos ), Role = r.U32( pos + 4 ) };
					r.Check( pos + 8, 1 );
					int length = data[pos + 8];
					r.Check( pos + 9, Math.Max( 0, length - 1 ) );
					swap.TexturePath = length <= 1 ? null : Encoding.ASCII.GetString( data.Slice( pos + 9, length - 1 ).ToArray() ).TrimEnd( '\0' );
					pos += 9 + Math.Max( 0, length - 1 );
					change.Textures.Add( swap );
				}
				choice.Options.Add( change );
				Choices.Add( choice );
			}
		}

		/// <summary>Bounds-checked reads from a span.</summary>
		ref struct SpanReader
		{
			readonly ReadOnlySpan<byte> data;
			readonly bool big;

			public SpanReader( ReadOnlySpan<byte> data, bool bigEndian )
			{
				this.data = data;
				big = bigEndian;
			}

			public void Check( int at, int size )
			{
				if ( at < 0 || size < 0 || (long)at + size > data.Length ) throw new InvalidDataException( "Form variation read past the end" );
			}

			public int U16( int at ) { Check( at, 2 ); return big ? BinaryPrimitives.ReadUInt16BigEndian( data.Slice( at ) ) : BinaryPrimitives.ReadUInt16LittleEndian( data.Slice( at ) ); }
			public int I16( int at ) { Check( at, 2 ); return big ? BinaryPrimitives.ReadInt16BigEndian( data.Slice( at ) ) : BinaryPrimitives.ReadInt16LittleEndian( data.Slice( at ) ); }
			public uint U32( int at ) { Check( at, 4 ); return big ? BinaryPrimitives.ReadUInt32BigEndian( data.Slice( at ) ) : BinaryPrimitives.ReadUInt32LittleEndian( data.Slice( at ) ); }
			public int I32( int at ) { Check( at, 4 ); return big ? BinaryPrimitives.ReadInt32BigEndian( data.Slice( at ) ) : BinaryPrimitives.ReadInt32LittleEndian( data.Slice( at ) ); }
			public ulong U64( int at ) { Check( at, 8 ); return big ? BinaryPrimitives.ReadUInt64BigEndian( data.Slice( at ) ) : BinaryPrimitives.ReadUInt64LittleEndian( data.Slice( at ) ); }
			public float F32( int at ) { Check( at, 4 ); return BitConverter.Int32BitsToSingle( I32( at ) ); }
		}
	}
}
