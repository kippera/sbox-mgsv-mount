using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>Which of the games' soldier voice banks a soldier speaks from.</summary>
	public enum VoiceLanguage { Russian, Afrikaans, English, Female, Child, GroundZeroes }

	/// <summary>One line the game can say for a callout: the dialogue event and the game's own speech label.</summary>
	public readonly struct VoiceLabel
	{
		public readonly string Event, Label;
		public VoiceLabel( string ev, string label ) { Event = ev; Label = label; }
		public override string ToString() => $"{Event}/{Label}";
	}

	/// <summary>
	/// The soldier callouts (the squad code's names, see FoxEngine.Npc.Callouts) mapped to the game's speech labels, read
	/// from the games' English subtitles of each label (dd_vox_ene: EVxnnn; the radio's are in <see cref="RadioLines"/>), and the
	/// bank each language is in. cover_me and reloading have no subtitled line: their picks are the closest subtitled ones.
	/// </summary>
	public static class VoiceLines
	{
		public const string SpeechEvent = "dd_vox_ene", RadioEvent = "dd_vox_cp_radio";
		public const string AssetFolder = "/Assets/tpp/sound/asset/";

		/// <summary>The game executable that holds the Vorbis codebook library, relative to the install folder.</summary>
		public static string Executable( bool groundZeroes ) => groundZeroes ? "MgsGroundZeroes.exe" : "mgsvtpp.exe";

		/// <summary>The languages a game has banks for.</summary>
		public static VoiceLanguage[] Languages( bool groundZeroes ) => groundZeroes
			? new[] { VoiceLanguage.GroundZeroes }
			: new[] { VoiceLanguage.Russian, VoiceLanguage.Afrikaans, VoiceLanguage.English, VoiceLanguage.Female, VoiceLanguage.Child };

		static VoiceLabel[] Speech( params string[] labels ) => Array.ConvertAll( labels, l => new VoiceLabel( SpeechEvent, l ) );

		/// <summary>Callout name to the labels it may use, most fitting first (any of them is picked at random).</summary>
		public static readonly Dictionary<string, VoiceLabel[]> Table = new Dictionary<string, VoiceLabel[]>
		{
			["notice"] = Speech( "EVN120", "EVN170", "EVN180" ),
			["contact"] = Speech( "EVC110", "EVN150", "EVB071" ),
			["cover_me"] = Speech( "EVC200", "EVC190" ),
			["moving"] = Speech( "EVC210" ),
			["flanking"] = Speech( "EVC100" ),
			["suppressing"] = Speech( "EVC290" ),
			["reloading"] = Speech( "EVC320" ),
			["grenade_out"] = Speech( "EVC290" ),
			["lost_sight"] = Speech( "EVB072", "EVE110", "EVB082", "EVC180" ),
			["searching"] = Speech( "EVE090", "EVE130", "EVE140", "EVE100" ),
			["all_clear"] = Speech( "EVE170", "EVE150", "EVE160", "EVE180" ),
			["man_down"] = Speech( "EVE080", "EVR100", "EVR120" ),
			["order_advance"] = Speech( "EVC390", "EVC020", "EVC041" ),
			["order_hold"] = Speech( "EVC040", "EVC030" ),
			// A comrade down: waking him, his body found, freeing one held up; he comes to; and giving up at gunpoint
			["wake_up"] = Speech( "EVR120", "EVR123" ),
			["body_found"] = Speech( "EVE080" ),
			["what_happened"] = Speech( "EVR180", "EVR100" ),
			["came_to"] = Speech( "EVR140" ),
			["give_up"] = Speech( "EVC440", "EVR061" ),
			["sniper"] = Speech( "EVR080" ),
			// In somebody's hands: strangled; what he tells at knifepoint (the banks hold these under ids whose names aren't
			// known); and a comrade who sees him held
			["choked"] = Speech( "EVD120", "EVD250" ),
			["talks"] = Speech( "#0000b898", "#9922977a" ),
			["let_him_go"] = Speech( "EVC420" ),
			// Stage 3d: the damage voices (EVD, no subtitles: wordless). Picked by length (VOICE_OUT): the short grunts
			// (0.1-0.26 s) for a hit, the longer cries (0.45-0.7 s) for a hard one
			["hurt"] = Speech( "EVD010", "EVD020", "EVD021", "EVD030", "EVD050", "EVD230" ),
			["hurt_bad"] = Speech( "EVD040", "EVD060", "EVD032" ),
		};

		/// <summary>
		/// EVC290 holds two variants: "Take this!" (first) and "Fire in the hole!" (second); these callouts pin theirs.
		/// Other callouts pick any variant.
		/// </summary>
		public static int PinnedVariant( string callout ) => callout == "suppressing" ? 0 : callout == "grenade_out" ? 1 : -1;

		/// <summary>The bank of a language (TPP's /Assets/tpp/sound/asset/; Ground Zeroes uses the same path in its own archives).</summary>
		/// <summary>
		/// The active decoy's speaker: two of Snake's lines (dialogue event DD_Player, character SNAK; 8 kHz, the speaker's
		/// own sound), as the game's decoy sound table names them. Every DD player bank holds both; vox_ddm_a is read.
		/// </summary>
		public const string DecoyEvent = "DD_Player", DecoySpeaker = "SNAK", DecoyBank = AssetFolder + "vox_ddm_a.sbp";
		public static readonly string[] DecoyLabels = { "PLM0020_001", "PLM0040" };

		public static string BankPath( VoiceLanguage language )
		{
			switch ( language )
			{
				case VoiceLanguage.Russian: return AssetFolder + "vox_ene_common_ru.sbp";
				case VoiceLanguage.Afrikaans: return AssetFolder + "vox_ene_common_af.sbp";
				case VoiceLanguage.Female: return AssetFolder + "vox_ene_common_fml.sbp";
				case VoiceLanguage.Child: return AssetFolder + "vox_child.sbp";
				default: return AssetFolder + "vox_ene_common.sbp";
			}
		}

		/// <summary>The speaker the dialogue tree is keyed by: ene_a..ene_d plus the language suffix.</summary>
		public static string Speaker( VoiceLanguage language, int voice )
		{
			string suffix = language == VoiceLanguage.Russian ? "_ru" : language == VoiceLanguage.Afrikaans ? "_af" : language == VoiceLanguage.Female ? "_fml" : "";
			return "ene_" + (char)( 'a' + ( ( voice % 4 ) + 4 ) % 4 ) + suffix;
		}

		/// <summary>Picks the language from a character's id/model path ("…/svs0_rfl_v00_a"), title and side.</summary>
		public static VoiceLanguage ForCharacter( string id, string title, bool groundZeroes, bool diamondDogs )
		{
			if ( groundZeroes ) return VoiceLanguage.GroundZeroes;
			string stem = id ?? "";
			int slash = stem.LastIndexOf( '/' );
			if ( slash >= 0 ) stem = stem.Substring( slash + 1 );
			stem = stem.ToLowerInvariant();
			bool female = ( title ?? "" ).IndexOf( "female", StringComparison.OrdinalIgnoreCase ) >= 0 || stem.Contains( "enef" ) || stem.StartsWith( "dds6" );
			if ( stem.StartsWith( "chd" ) ) return VoiceLanguage.Child;
			if ( female ) return VoiceLanguage.Female;
			if ( diamondDogs || stem.StartsWith( "dd" ) ) return VoiceLanguage.English;
			if ( stem.StartsWith( "sv" ) ) return VoiceLanguage.Russian;
			if ( stem.StartsWith( "pf" ) ) return VoiceLanguage.Afrikaans;
			return VoiceLanguage.English;
		}
	}

	/// <summary>One playable line: Ogg Vorbis bytes, or raw PCM for the few plain wems.</summary>
	public sealed class VoiceClip
	{
		public string Name;
		public byte[] Data;
		public bool Pcm;
		public int Channels, Rate, Bits;
		public float Seconds;
	}

	/// <summary>
	/// The callout lines of one language bank, decoded up front so the 50 MB bank needn't stay in memory: per speaker,
	/// per callout, per label, its variants as clips. Engine-neutral (the mount turns clips into sounds).
	/// </summary>
	public sealed class VoiceBank
	{
		public readonly VoiceLanguage Language;
		/// <summary>(speaker voice 0..3, callout) to its labels, each with the clips of its variants.</summary>
		readonly Dictionary<(int, string), List<List<VoiceClip>>> lines = new Dictionary<(int, string), List<List<VoiceClip>>>();
		public readonly List<string> Problems = new List<string>();
		public int Resolved, Missing, Failed;

		/// <summary>
		/// Takes of a line whose wem the bank doesn't hold while the line's other takes play (the damage grunts, EVD*, have
		/// a few): skipped, not problems. A line with no playable take at all still reports each one.
		/// </summary>
		public int SkippedTakes;

		/// <summary>The radio's lines (<see cref="RadioLines"/>), by voice (-1: the post) and label; and those the bank should hold but doesn't.</summary>
		readonly Dictionary<(int, uint), List<VoiceClip>> radio = new Dictionary<(int, uint), List<VoiceClip>>();
		public readonly List<string> RadioMissing = new List<string>();

		public int RadioCount => radio.Count;
		public IEnumerable<VoiceClip> RadioClips { get { foreach ( var clips in radio.Values ) foreach ( var clip in clips ) yield return clip; } }

		/// <summary>A take of a radio line picked by a seed; null if the bank has none.</summary>
		public VoiceClip Radio( int voice, uint label, int seed ) =>
			radio.TryGetValue( (voice, label), out var takes ) && takes.Count > 0 ? takes[(int)( (uint)seed % (uint)takes.Count )] : null;

		/// <summary>What they say when nothing is up (<see cref="SoldierTalk"/>), by voice and label; and what the bank lacks of it.</summary>
		readonly Dictionary<(int, uint), VoiceClip> talk = new Dictionary<(int, uint), VoiceClip>();
		public readonly List<string> TalkMissing = new List<string>();

		public int TalkCount => talk.Count;
		public IEnumerable<VoiceClip> TalkClips => talk.Values;

		public VoiceClip Talk( int voice, uint label ) => talk.TryGetValue( (voice, label), out var clip ) ? clip : null;

		void BuildTalk( WwiseBank wwise, WwiseCodebooks books )
		{
			uint ev = WwiseBank.Fnv1Lower( VoiceLines.SpeechEvent );
			for ( int voice = 0; voice < 4; voice++ )
			{
				string speaker = VoiceLines.Speaker( Language, voice );
				foreach ( var label in SoldierTalk.Needed( Language, voice ) )
				{
					var problems = new List<string>();
					uint node = wwise.ResolveDialogue( ev, new[] { WwiseBank.Fnv1Lower( speaker ), label } );
					VoiceClip found = null;
					if ( node != 0 )
						foreach ( var variant in wwise.Variants( node ) )
							foreach ( var wem in variant )
								found ??= Decode( wwise, wem, $"{speaker}_{label:x8}_{wem:x8}", books, problems );
					if ( found != null ) talk[(voice, label)] = found;
					else TalkMissing.Add( $"{speaker}/{label:x8}{( problems.Count > 0 ? ": " + problems[0] : "" )}" );
				}
			}
		}

		void BuildRadio( WwiseBank wwise, WwiseCodebooks books )
		{
			if ( Language == VoiceLanguage.Child || Language == VoiceLanguage.GroundZeroes ) return;
			uint ev = WwiseBank.Fnv1Lower( VoiceLines.RadioEvent );
			for ( int voice = RadioLines.Post; voice < 4; voice++ )
			{
				string speaker = voice == RadioLines.Post ? RadioLines.PostSpeaker( Language ) : VoiceLines.Speaker( Language, voice );
				if ( speaker == null ) continue;
				foreach ( var label in RadioLines.Needed( voice == RadioLines.Post ) )
				{
					var takes = new List<VoiceClip>();
					var problems = new List<string>();
					uint node = wwise.ResolveDialogue( ev, new[] { WwiseBank.Fnv1Lower( speaker ), label } );
					if ( node != 0 )
						foreach ( var variant in wwise.Variants( node ) )
							foreach ( var wem in variant )
								if ( Decode( wwise, wem, $"{speaker}_{label:x8}_{wem:x8}", books, problems ) is { } clip ) takes.Add( clip );
					if ( takes.Count > 0 ) radio[(voice, label)] = takes;
					else RadioMissing.Add( $"{speaker}/{label:x8}{( problems.Count > 0 ? ": " + problems[0] : "" )}" );
				}
			}
		}

		public VoiceBank( VoiceLanguage language ) { Language = language; }

		/// <summary>A label's id: its name's hash, or the id itself after a #, in hex.</summary>
		static uint LabelId( string label ) => label[0] == '#' ? Convert.ToUInt32( label.Substring( 1 ), 16 ) : WwiseBank.Fnv1Lower( label );

		/// <summary>Decodes every callout label for the four speakers from a bank package's bytes.</summary>
		public static VoiceBank Build( VoiceLanguage language, byte[] package, WwiseCodebooks books )
		{
			var bank = new VoiceBank( language );
			var wwise = new WwiseBank( SoundPackage.Read( package ) );
			var decoded = new Dictionary<uint, VoiceClip>();
			for ( int voice = 0; voice < 4; voice++ )
			{
				string speaker = VoiceLines.Speaker( language, voice );
				foreach ( var pair in VoiceLines.Table )
				{
					var perLabel = new List<List<VoiceClip>>();
					foreach ( var label in pair.Value )
					{
						var clips = new List<VoiceClip>();
						int problemsBefore = bank.Problems.Count;
						uint node = wwise.ResolveDialogue( WwiseBank.Fnv1Lower( label.Event ),
							new[] { WwiseBank.Fnv1Lower( speaker ), LabelId( label.Label ) }, anyFirst: true );
						if ( node == 0 ) { bank.Missing++; perLabel.Add( clips ); continue; }
						var variants = wwise.Variants( node );
						int pinned = VoiceLines.PinnedVariant( pair.Key );
						for ( int v = 0; v < variants.Count; v++ )
						{
							if ( pinned >= 0 && variants.Count > 1 && v != pinned ) continue;
							foreach ( var wem in variants[v] )
							{
								if ( !decoded.TryGetValue( wem, out var clip ) )
								{
									clip = Decode( wwise, wem, $"{speaker}_{label.Label}_{v}_{wem:x8}", books, bank.Problems );
									decoded[wem] = clip;
								}
								if ( clip != null ) clips.Add( clip );
							}
						}
						if ( clips.Count > 0 )
						{
							bank.Resolved++;
							// Other takes of this line play: a take the bank lacks is skipped, not a problem
							for ( int i = bank.Problems.Count - 1; i >= problemsBefore; i-- )
								if ( bank.Problems[i].EndsWith( "not in the bank", StringComparison.Ordinal ) )
								{
									bank.Problems.RemoveAt( i );
									bank.SkippedTakes++;
								}
						}
						else bank.Failed++;
						perLabel.Add( clips );
					}
					bank.lines[(voice, pair.Key)] = perLabel;
				}
			}
			bank.BuildRadio( wwise, books );
			bank.BuildTalk( wwise, books );
			return bank;
		}

		/// <summary>
		/// The clips of <paramref name="labels"/> of one speaker of dialogue event <paramref name="ev"/> in a bank package
		/// (every variant of each, in order); problems are added to <paramref name="problems"/>.
		/// </summary>
		public static List<VoiceClip> Lines( byte[] package, WwiseCodebooks books, string ev, string speaker, IEnumerable<string> labels, List<string> problems )
		{
			var wwise = new WwiseBank( SoundPackage.Read( package ) );
			var clips = new List<VoiceClip>();
			foreach ( var label in labels )
			{
				uint node = wwise.ResolveDialogue( WwiseBank.Fnv1Lower( ev ), new[] { WwiseBank.Fnv1Lower( speaker ), WwiseBank.Fnv1Lower( label ) }, anyFirst: false );
				if ( node == 0 ) { problems.Add( $"{speaker}/{label}: not in the bank" ); continue; }
				var variants = wwise.Variants( node );
				for ( int v = 0; v < variants.Count; v++ )
					foreach ( var wem in variants[v] )
						if ( Decode( wwise, wem, $"{speaker}_{label}_{v}_{wem:x8}", books, problems ) is { } clip ) clips.Add( clip );
			}
			return clips;
		}

		static VoiceClip Decode( WwiseBank bank, uint wem, string name, WwiseCodebooks books, List<string> problems )
		{
			try
			{
				var bytes = bank.ReadWem( wem );
				if ( bytes == null ) { problems.Add( $"{name}: wem {wem:x8} not in the bank" ); return null; }
				var riff = WwiseRiff.Read( bytes );
				if ( riff.IsPcm )
				{
					var pcm = new byte[riff.DataSize];
					Buffer.BlockCopy( bytes, riff.DataOffset, pcm, 0, riff.DataSize );
					int bits = riff.BitsPerSample == 0 ? 16 : riff.BitsPerSample;
					return new VoiceClip { Name = name, Data = pcm, Pcm = true, Channels = riff.Channels, Rate = (int)riff.Rate, Bits = bits,
						Seconds = pcm.Length / (float)Math.Max( 1, riff.Channels * riff.Rate * bits / 8 ) };
				}
				if ( books == null ) { problems.Add( $"{name}: no codebook library for Vorbis" ); return null; }
				var ogg = WwiseVorbis.ToOgg( riff, books, out var info );
				return new VoiceClip { Name = name, Data = ogg, Channels = info.Channels, Rate = info.Rate, Bits = 16, Seconds = info.Samples / (float)Math.Max( 1, info.Rate ) };
			}
			catch ( Exception e )
			{
				problems.Add( $"{name}: {e.Message}" );
				return null;
			}
		}

		/// <summary>The labels of a callout for a speaker (each a list of variant clips; empty lists for labels not found).</summary>
		public IReadOnlyList<List<VoiceClip>> Labels( int voice, string callout ) =>
			lines.TryGetValue( (( voice % 4 + 4 ) % 4, callout), out var found ) ? found : (IReadOnlyList<List<VoiceClip>>)Array.Empty<List<VoiceClip>>();

		/// <summary>A clip for a callout picked by a seed (the same seed picks the same line on every machine); null if none.</summary>
		public VoiceClip Pick( int voice, string callout, int seed )
		{
			var labels = Labels( voice, callout );
			int total = 0;
			foreach ( var l in labels ) total += l.Count;
			if ( total == 0 ) return null;
			int n = (int)( (uint)seed % (uint)total );
			foreach ( var l in labels )
			{
				if ( n < l.Count ) return l[n];
				n -= l.Count;
			}
			return null;
		}

		public long Bytes
		{
			get
			{
				var seen = new HashSet<VoiceClip>();
				long total = 0;
				foreach ( var labels in lines.Values )
					foreach ( var l in labels )
						foreach ( var c in l )
							if ( seen.Add( c ) ) total += c.Data.Length;
				foreach ( var c in RadioClips )
					if ( seen.Add( c ) ) total += c.Data.Length;
				foreach ( var c in TalkClips )
					if ( seen.Add( c ) ) total += c.Data.Length;
				return total;
			}
		}
	}
}
