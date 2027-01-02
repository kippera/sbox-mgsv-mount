using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>
	/// A talk two soldiers have at ease: whose turn each line is (the voice, a to d, it was recorded with) and the line's label
	/// (its hash; their names aren't known). Some go on to the words one hands his watch over with.
	/// </summary>
	public sealed class SoldierChat
	{
		public readonly string Voices, ByeVoices;
		public readonly uint[] Lines, Bye;

		public SoldierChat( string voices, uint[] lines, string byeVoices = "", uint[] bye = null )
		{
			Voices = voices; Lines = lines; ByeVoices = byeVoices; Bye = bye ?? Array.Empty<uint>();
		}

		/// <summary>The two voices of it, the one that starts first.</summary>
		public char First => Voices[0];
		public char Second { get { foreach ( char c in Voices ) if ( c != Voices[0] ) return c; return Voices[0]; } }

		public bool Is( char one, char other ) => one == First && other == Second || one == Second && other == First;
	}

	/// <summary>
	/// What The Phantom Pain's soldiers say when nothing is up (dialogue event dd_vox_ene): their talks at a post, the words of
	/// a relief, and Diamond Dogs' greetings to the Boss. Put together from the recordings' running numbers and read against
	/// the games' English subtitles; three talks for each pair of voices, the shorter ones.
	/// </summary>
	public static class SoldierTalk
	{
		static readonly SoldierChat[] russian =
		{
			new SoldierChat( "abbbaab", new uint[] { 0xeb6b934f, 0xeb6b934c, 0xeb6b934d, 0xeb6b934a, 0xeb6b934b, 0xeb6b9348, 0xeb6b9349 }, "ba", new uint[] { 0xeb6b9346, 0xeb6b9347 } ),
			new SoldierChat( "abbaba", new uint[] { 0x5a3f92a3, 0x5a3f92a0, 0x5a3f92a1, 0x5a3f92a6, 0x5a3f92a7, 0x5a3f92a4 }, "aba", new uint[] { 0x5a3f92a5, 0x5a3f92aa, 0x5a3f92ab } ),
			new SoldierChat( "bbaabba", new uint[] { 0xd291feda, 0xd291fed9, 0xd291fed8, 0xd291fedf, 0xd291fede, 0xd291fedd, 0xd291fedc }, "ba", new uint[] { 0xd291fed3, 0xd291fed2 } ),
			new SoldierChat( "ccaaac", new uint[] { 0x7a9d2b72, 0x7a9d2b71, 0x7a9d2b70, 0x7a9d2b77, 0x7a9d2b76, 0x7a9d2b75 }, "ac", new uint[] { 0x7a9d2b74, 0x7a9d2b7b } ),
			new SoldierChat( "accaac", new uint[] { 0x03ab14a8, 0x03ab14ab, 0x03ab14aa, 0x03ab14ad, 0x03ab14ac, 0x03ab14af }, "ac", new uint[] { 0x03ab14ae, 0x03ab14a1 } ),
			new SoldierChat( "aaccaac", new uint[] { 0x3da31240, 0x3da31243, 0x3da31242, 0x3da31245, 0x3da31244, 0x3da31247, 0x3da31246 }, "ac", new uint[] { 0x3da31249, 0x3da31248 } ),
			new SoldierChat( "addad", new uint[] { 0xb82f4e91, 0xb82f4e92, 0xb82f4e93, 0xb82f4e94, 0xb82f4e95 }, "ad", new uint[] { 0xb82f4e96, 0xb82f4e97 } ),
			new SoldierChat( "ddaad", new uint[] { 0xeebb5eae, 0xeebb5ead, 0xeebb5eac, 0xeebb5eab, 0xeebb5eaa }, "da", new uint[] { 0xeebb5ea9, 0xeebb5ea8 } ),
			new SoldierChat( "adadaad", new uint[] { 0xd7736928, 0xd773692b, 0xd773692a, 0xd773692d, 0xd773692c, 0xd773692f, 0xd773692e }, "dda", new uint[] { 0xd7736921, 0xd7736920, 0xd67367b6 } ),
			new SoldierChat( "bcccb", new uint[] { 0x3727c06f, 0x3727c06c, 0x3727c06d, 0x3727c06a, 0x3727c06b }, "cb", new uint[] { 0x3727c068, 0x3727c069 } ),
			new SoldierChat( "cbccb", new uint[] { 0x82ad7db1, 0x82ad7db2, 0x82ad7db3, 0x82ad7db4, 0x82ad7db5 }, "cbc", new uint[] { 0x82ad7db6, 0x82ad7db7, 0x82ad7db8 } ),
			new SoldierChat( "bcbccbbc", new uint[] { 0x9a7497ab, 0x9a7497a8, 0x9a7497a9, 0x9a7497ae, 0x9a7497af, 0x9a7497ac, 0x9a7497ad, 0x9a7497a2 }, "cb", new uint[] { 0x9a7497a3, 0x9b74991d } ),
			new SoldierChat( "dbbddb", new uint[] { 0x7fc20686, 0x7fc20687, 0x7fc20680, 0x7fc20681, 0x7fc20682, 0x7fc20683 }, "bd", new uint[] { 0x7fc2068c, 0x7fc2068d } ),
			new SoldierChat( "bddbbbdb", new uint[] { 0xa816c3c1, 0xa816c3c2, 0xa816c3c3, 0xa816c3c4, 0xa816c3c5, 0xa816c3c6, 0xa816c3c7, 0xa816c3c8 }, "d", new uint[] { 0xa816c3c9 } ),
			new SoldierChat( "bdddbd", new uint[] { 0xc283b32e, 0xc283b32d, 0xc283b32c, 0xc283b32b, 0xc283b32a, 0xc283b329 }, "bd", new uint[] { 0xc283b328, 0xc283b327 } ),
			new SoldierChat( "cddcd", new uint[] { 0xd307adb9, 0xd307adba, 0xd307adbb, 0xd307adbc, 0xd307adbd }, "cd", new uint[] { 0xd307adbe, 0xd307adbf } ),
			new SoldierChat( "ddccd", new uint[] { 0x8b7a43fe, 0x8b7a43fd, 0x8b7a43fc, 0x8b7a43fb, 0x8b7a43fa }, "c", new uint[] { 0x8b7a43f9 } ),
			new SoldierChat( "ddcdcddc", new uint[] { 0x2cc5f9d4, 0x2cc5f9d7, 0x2cc5f9d6, 0x2cc5f9d1, 0x2cc5f9d0, 0x2cc5f9d3, 0x2cc5f9d2, 0x2cc5f9dd }, "cd", new uint[] { 0x2cc5f9dc, 0x2bc5f862 } ),
		};

		static readonly SoldierChat[] afrikaans =
		{
			new SoldierChat( "aabbba", new uint[] { 0x8b7a43fe, 0x8b7a43fd, 0x8b7a43fc, 0x8b7a43fb, 0x8b7a43fa, 0x8b7a43f9 }, "b", new uint[] { 0x8b7a43f8 } ),
			new SoldierChat( "abaaba", new uint[] { 0x82ad7db1, 0x82ad7db2, 0x82ad7db3, 0x82ad7db4, 0x82ad7db5, 0x82ad7db6 }, "ba", new uint[] { 0x82ad7db7, 0x82ad7db8 } ),
			new SoldierChat( "abbaaaba", new uint[] { 0xa816c3c1, 0xa816c3c2, 0xa816c3c3, 0xa816c3c4, 0xa816c3c5, 0xa816c3c6, 0xa816c3c7, 0xa816c3c8 }, "b", new uint[] { 0xa816c3c9 } ),
			new SoldierChat( "ccaaac", new uint[] { 0x7a9d2b72, 0x7a9d2b71, 0x7a9d2b70, 0x7a9d2b77, 0x7a9d2b76, 0x7a9d2b75 }, "ac", new uint[] { 0x7a9d2b74, 0x7a9d2b7b } ),
			new SoldierChat( "caacca", new uint[] { 0x3727c06f, 0x3727c06c, 0x3727c06d, 0x3727c06a, 0x3727c06b, 0x3727c068 }, "ca", new uint[] { 0x3727c069, 0x3727c066 } ),
			new SoldierChat( "ccacaac", new uint[] { 0x29267cd5, 0x29267cd6, 0x29267cd7, 0x29267cd0, 0x29267cd1, 0x29267cd2, 0x29267cd3 }, "a", new uint[] { 0x29267cdc } ),
			new SoldierChat( "addaad", new uint[] { 0x7fc20686, 0x7fc20687, 0x7fc20680, 0x7fc20681, 0x7fc20682, 0x7fc20683 }, "ad", new uint[] { 0x7fc2068c, 0x7fc2068d } ),
			new SoldierChat( "addaad", new uint[] { 0x03ab14a8, 0x03ab14ab, 0x03ab14aa, 0x03ab14ad, 0x03ab14ac, 0x03ab14af }, "ad", new uint[] { 0x03ab14ae, 0x03ab14a1 } ),
			new SoldierChat( "aaddaad", new uint[] { 0xd291feda, 0xd291fed9, 0xd291fed8, 0xd291fedf, 0xd291fede, 0xd291fedd, 0xd291fedc }, "ad", new uint[] { 0xd291fed3, 0xd291fed2 } ),
			new SoldierChat( "bcbbccb", new uint[] { 0xf6fe77f3, 0xf6fe77f0, 0xf6fe77f1, 0xf6fe77f6, 0xf6fe77f7, 0xf6fe77f4, 0xf6fe77f5 }, "cb", new uint[] { 0xf6fe77fa, 0xf6fe77fb } ),
			new SoldierChat( "bcccbbc", new uint[] { 0xeb6b934f, 0xeb6b934c, 0xeb6b934d, 0xeb6b934a, 0xeb6b934b, 0xeb6b9348, 0xeb6b9349 }, "bc", new uint[] { 0xeb6b9346, 0xeb6b9347 } ),
			new SoldierChat( "bcccbbcb", new uint[] { 0x71d92968, 0x71d9296b, 0x71d9296a, 0x71d9296d, 0x71d9296c, 0x71d9296f, 0x71d9296e, 0x71d92961 }, "c", new uint[] { 0x71d92960 } ),
			new SoldierChat( "dbddb", new uint[] { 0xb82f4e91, 0xb82f4e92, 0xb82f4e93, 0xb82f4e94, 0xb82f4e95 }, "db", new uint[] { 0xb82f4e96, 0xb82f4e97 } ),
			new SoldierChat( "ddbbd", new uint[] { 0xeebb5eae, 0xeebb5ead, 0xeebb5eac, 0xeebb5eab, 0xeebb5eaa }, "bd", new uint[] { 0xeebb5ea9, 0xeebb5ea8 } ),
			new SoldierChat( "dbdbddb", new uint[] { 0x4b8ce3f9, 0x4b8ce3fa, 0x4b8ce3fb, 0x4b8ce3fc, 0x4b8ce3fd, 0x4b8ce3fe, 0x4b8ce3ff }, "db", new uint[] { 0x4b8ce3f0, 0x4b8ce3f1 } ),
			new SoldierChat( "cddcdc", new uint[] { 0x5a3f92a3, 0x5a3f92a0, 0x5a3f92a1, 0x5a3f92a6, 0x5a3f92a7, 0x5a3f92a4 }, "dcd", new uint[] { 0x5a3f92a5, 0x5a3f92aa, 0x5a3f92ab } ),
			new SoldierChat( "ccdcdccd", new uint[] { 0x2cc5f9d4, 0x2cc5f9d7, 0x2cc5f9d6, 0x2cc5f9d1, 0x2cc5f9d0, 0x2cc5f9d3, 0x2cc5f9d2, 0x2cc5f9dd }, "cd", new uint[] { 0x2cc5f9dc, 0x2bc5f862 } ),
			new SoldierChat( "cddcccd", new uint[] { 0x629f969e, 0x629f969d, 0x629f969c, 0x629f969b, 0x629f969a, 0x629f9699, 0x629f9698 }, "cd", new uint[] { 0x629f9697, 0x629f9696 } ),
		};

		static readonly SoldierChat[] english =
		{
			new SoldierChat( "aabbbaaabbba", new uint[] { 0x1bb37850, 0x1bb37853, 0x1bb37852, 0x1bb37855, 0x1bb37854, 0x1bb37857, 0x1bb37856, 0x1bb37859, 0x1bb37858, 0x1ab376fe, 0x1ab376ff, 0x1ab376fc } ),
			new SoldierChat( "caaccaaaac", new uint[] { 0xe71bc8f5, 0xe71bc8f6, 0xe71bc8f7, 0xe71bc8f0, 0xe71bc8f1, 0xe71bc8f2, 0xe71bc8f3, 0xe71bc8fc, 0xe71bc8fd, 0xe81bca67 } ),
			new SoldierChat( "ccaacccaac", new uint[] { 0xb02f445f, 0xb02f445c, 0xb02f445d, 0xb02f445a, 0xb02f445b, 0xb02f4458, 0xb02f4459, 0xb02f4456, 0xb02f4457, 0xb12f4631 } ),
			new SoldierChat( "addaadda", new uint[] { 0x969121ce, 0x969121cd, 0x969121cc, 0x969121cb, 0x969121ca, 0x969121c9, 0x969121c8, 0x969121c7 } ),
			new SoldierChat( "bcccbbccbc", new uint[] { 0xa960df6f, 0xa960df6c, 0xa960df6d, 0xa960df6a, 0xa960df6b, 0xa960df68, 0xa960df69, 0xa960df66, 0xa960df67, 0xaa60e0c1 } ),
			new SoldierChat( "bccbccbbc", new uint[] { 0x343d5b25, 0x343d5b26, 0x343d5b27, 0x343d5b20, 0x343d5b21, 0x343d5b22, 0x343d5b23, 0x343d5b2c, 0x343d5b2d } ),
			new SoldierChat( "bcbcbcbcbccb", new uint[] { 0x0dc03122, 0x0dc03121, 0x0dc03120, 0x0dc03127, 0x0dc03126, 0x0dc03125, 0x0dc03124, 0x0dc0312b, 0x0dc0312a, 0x0cc02fb0, 0x0cc02fb1, 0x0cc02fb2 } ),
			new SoldierChat( "dbdbbbd", new uint[] { 0x7b9794e0, 0x7b9794e3, 0x7b9794e2, 0x7b9794e5, 0x7b9794e4, 0x7b9794e7, 0x7b9794e6 } ),
			new SoldierChat( "dbddbdbbddbd", new uint[] { 0xa70f6b13, 0xa70f6b10, 0xa70f6b11, 0xa70f6b16, 0xa70f6b17, 0xa70f6b14, 0xa70f6b15, 0xa70f6b1a, 0xa70f6b1b, 0xa80f6c85, 0xa80f6c84, 0xa80f6c87 } ),
			new SoldierChat( "cddcccdcd", new uint[] { 0x82148c43, 0x82148c40, 0x82148c41, 0x82148c46, 0x82148c47, 0x82148c44, 0x82148c45, 0x82148c4a, 0x82148c4b } ),
			new SoldierChat( "cdcddccdcd", new uint[] { 0x4c8f5a04, 0x4c8f5a07, 0x4c8f5a06, 0x4c8f5a01, 0x4c8f5a00, 0x4c8f5a03, 0x4c8f5a02, 0x4c8f5a0d, 0x4c8f5a0c, 0x4b8f5892 } ),
		};

		public static SoldierChat[] Chats( VoiceLanguage language ) => language switch
		{
			VoiceLanguage.Russian => russian, VoiceLanguage.Afrikaans => afrikaans, VoiceLanguage.English => english, _ => Array.Empty<SoldierChat>(),
		};

		// A relief, by voice (a to d), in Russian and Afrikaans: he comes late and is asked where he was, or asks whether it was
		// long and is told it's all right; he asks whether anything happened (two ways), and nothing did
		public static readonly uint[] Late = { 0x6b0d8733, 0x6b0d8730, 0x6b0d8731, 0x6b0d8736 }, AtLast = { 0x83e71ba4, 0x83e71ba7, 0x83e71ba6, 0x83e71ba1 },
			Waited = { 0x9d358c15, 0x9d358c16, 0x9d358c17, 0x9d358c10 }, NoMatter = { 0x18d6083e, 0x18d6083d, 0x18d6083c, 0x18d6083b },
			Unusual = { 0x5f7aa28f, 0x5f7aa28c, 0x5f7aa28d, 0x5f7aa28a }, Quiet = { 0xcafed680, 0xcafed683, 0xcafed682, 0xcafed685 },
			Action = { 0x458b12d1, 0x458b12d2, 0x458b12d3, 0x458b12d4 }, Nothing = { 0x46a10e1a, 0x46a10e19, 0x46a10e18, 0x46a10e1f };

		/// <summary>The line of one of the sets above a voice has (the third Afrikaans voice has <see cref="Quiet"/> under the second's label).</summary>
		public static uint Line( VoiceLanguage language, uint[] set, int voice ) =>
			set[set == Quiet && language == VoiceLanguage.Afrikaans && voice == 2 ? 1 : voice];

		public static bool HasRelief( VoiceLanguage language ) => language == VoiceLanguage.Russian || language == VoiceLanguage.Afrikaans;

		/// <summary>To the Boss as he comes by: every voice has its own words under each.</summary>
		public static readonly uint[] Greetings = { 0xd33640a3, 0x60395d11, 0x5d395858 };

		/// <summary>Diamond Dogs' languages: the men's and the women's.</summary>
		public static bool Greets( VoiceLanguage language ) => language == VoiceLanguage.English || language == VoiceLanguage.Female;

		/// <summary>Every line a voice (0 to 3) of a language's bank is asked for.</summary>
		public static HashSet<uint> Needed( VoiceLanguage language, int voice )
		{
			var labels = new HashSet<uint>();
			char letter = (char)( 'a' + voice );
			foreach ( var chat in Chats( language ) )
			{
				for ( int i = 0; i < chat.Lines.Length; i++ ) if ( chat.Voices[i] == letter ) labels.Add( chat.Lines[i] );
				for ( int i = 0; i < chat.Bye.Length; i++ ) if ( chat.ByeVoices[i] == letter ) labels.Add( chat.Bye[i] );
			}
			if ( HasRelief( language ) )
				foreach ( var line in new[] { Late, AtLast, Waited, NoMatter, Unusual, Quiet, Action, Nothing } ) labels.Add( Line( language, line, voice ) );
			if ( Greets( language ) ) labels.UnionWith( Greetings );
			return labels;
		}
	}
}
