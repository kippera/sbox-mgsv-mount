using System;
using System.Collections.Generic;

namespace FoxEngine.Formats
{
	/// <summary>Something a soldier radios to his command post (or it to him), and what it answers.</summary>
	public sealed class RadioCall
	{
		public string Name;

		/// <summary>0 calm, 1 wary, 2 in a fight: each call sign, answer and "out" is recorded in all three tones.</summary>
		public int Tone;

		/// <summary>What he reports, and the post's answers (one of each is picked; empty: nobody answers).</summary>
		public uint[] Reports, Replies;

		/// <summary>The post calls everyone first and says <see cref="Replies"/>; a soldier then confirms with <see cref="Reports"/>.</summary>
		public bool FromPost;

		/// <summary>He just had the post on the radio: no call signs again.</summary>
		public bool FollowUp;

		/// <summary>Seconds before his side makes this call again.</summary>
		public float Cooldown;
	}

	/// <summary>A soldier's call sign: how he calls the post, how it answers him, and how it calls when he falls silent. By tone.</summary>
	public sealed class RadioSign
	{
		public uint[] Calls, Answers;
		public uint Missing;
	}

	/// <summary>
	/// The Phantom Pain's radio talk between soldiers and their command post (dialogue event dd_vox_cp_radio): the soldiers'
	/// halves are spoken by the four soldier voices, the post's by one of its own (CP_a, with _ru and _af), recorded as it
	/// sounds over the radio. The lines are known by their label's hash; those whose label isn't known are given as that.
	/// </summary>
	public static class RadioLines
	{
		public const string Alert = "alert", Attacked = "attacked", Uav = "uav", ManDown = "man_down", Lost = "lost", SearchOver = "search_over",
			StandDown = "stand_down", Heard = "heard", Glimpsed = "glimpsed", Gunfire = "gunfire", Explosion = "explosion", Nothing = "nothing",
			BodyFound = "body_found", Unconscious = "unconscious", CameTo = "came_to", HeldUp = "held_up", Sniped = "sniped", Reinforce = "reinforce", ShiftChange = "shift_change",
			MortarAsk = "mortar_ask", MortarOrder = "mortar_order", MortarReady = "mortar_ready", MortarDone = "mortar_done";

		/// <summary>The voice number of the post itself, beside the soldiers' 0 to 3.</summary>
		public const int Post = -1;

		static uint[] L( params string[] labels ) => Array.ConvertAll( labels, WwiseBank.Fnv1Lower );

		public static readonly Dictionary<string, RadioCall> Calls = All(
			new RadioCall { Name = Alert, Tone = 2, Cooldown = 20, Reports = L( "CPR0010_00", "CPR0021_00" ), Replies = L( "CPR0010_01", "CPR0021_01", "CPR0020_01" ) },
			new RadioCall { Name = Attacked, Tone = 2, Cooldown = 20, Reports = L( "CPR0032_00", "CPR0033_00" ), Replies = L( "CPR0032_01", "CPR0033_01" ) },
			new RadioCall { Name = Uav, Tone = 2, Cooldown = 30, FromPost = true, Reports = L( "CPR0022_01" ), Replies = L( "CPR0500_00" ) },
			new RadioCall { Name = ManDown, Tone = 2, Cooldown = 45, Reports = new[] { 0x986cf401u }, Replies = L( "CPR0040_01" ) },
			new RadioCall { Name = Lost, Tone = 1, Cooldown = 30, Reports = L( "CPR0051_00", "CPR0060_00" ), Replies = L( "CPR0051_01", "CPR0060_01" ) },
			new RadioCall { Name = SearchOver, Tone = 1, Cooldown = 60, Reports = L( "CPR0070_00", "CPR0071_00" ), Replies = L( "CPR0070_01" ) },
			new RadioCall { Name = StandDown, Tone = 0, Cooldown = 60, Reports = L( "CPR0079_00", "CPR0080_00" ), Replies = L( "CPR0080_01" ) },
			new RadioCall { Name = Heard, Tone = 0, Cooldown = 40, Reports = L( "CPR0295_00" ), Replies = L( "CPR0295_01" ) },
			new RadioCall { Name = Glimpsed, Tone = 0, Cooldown = 40, Reports = L( "CPR0290_00" ), Replies = L( "CPR0290_01" ) },
			new RadioCall { Name = Gunfire, Tone = 1, Cooldown = 30, Reports = L( "CPR0030_00" ), Replies = L( "CPR0030_01" ) },
			new RadioCall { Name = Explosion, Tone = 1, Cooldown = 30, Reports = L( "CPR0031_00" ), Replies = L( "CPR0030_01", "CPR0036_01" ) },
			new RadioCall { Name = Nothing, Tone = 0, Cooldown = 20, FollowUp = true, Reports = L( "CPR0300_00" ), Replies = L( "CPR0300_01" ) },
			new RadioCall { Name = BodyFound, Tone = 1, Cooldown = 20, Reports = L( "CPR0040_00" ), Replies = L( "CPR0040_01" ) },
			new RadioCall { Name = Unconscious, Tone = 1, Cooldown = 20, Reports = L( "CPR0420_00" ), Replies = L( "CPR0036_01" ) },
			new RadioCall { Name = CameTo, Tone = 1, Cooldown = 20, Reports = L( "CPR0400_00" ), Replies = L( "CPR0040_01" ) },
			new RadioCall { Name = HeldUp, Tone = 1, Cooldown = 20, Reports = L( "CPR0410_00" ), Replies = L( "CPR0040_01" ) },
			new RadioCall { Name = Sniped, Tone = 2, Cooldown = 60, Reports = L( "CPR0150_00" ), Replies = L( "CPR0150_01" ) },
			new RadioCall { Name = Reinforce, Tone = 2, Cooldown = 60, Reports = L( "CPR0090_00", "CPR0100_00" ), Replies = L( "CPR0090_01" ) },
			new RadioCall { Name = ShiftChange, Tone = 0, Cooldown = 300, FromPost = true, Reports = L(), Replies = L( "CPR0330_00" ) },
			// A mortar: one in the fight asks for it, or the post orders it; its gunner is ready, and is told to begin; and after
			new RadioCall { Name = MortarAsk, Tone = 2, Cooldown = 90, Reports = L( "CPR0182_00" ), Replies = L( "CPR0181_00" ) },
			new RadioCall { Name = MortarOrder, Tone = 2, Cooldown = 90, FromPost = true, Reports = L( "CPR0180_01" ), Replies = L( "CPR0180_00" ) },
			new RadioCall { Name = MortarReady, Tone = 2, Cooldown = 30, FollowUp = true, Reports = L( "CPR0190_00" ), Replies = L( "CPR0190_01" ) },
			new RadioCall { Name = MortarDone, Tone = 1, Cooldown = 60, Reports = L( "CPR0191_00" ), Replies = L( "CPR0191_01" ) } );

		static Dictionary<string, RadioCall> All( params RadioCall[] calls )
		{
			var all = new Dictionary<string, RadioCall>();
			foreach ( var call in calls ) all[call.Name] = call;
			return all;
		}

		/// <summary>The post to everyone, its "out", and its alarm when a soldier it was talking to doesn't answer.</summary>
		public static readonly uint[] Everyone = { 0xab3558a5, 0xbe58fc5c, 0x40da633a }, Out = { 0xe0eea677, 0x3589c206, 0x6c7c5d3c };
		public static readonly uint Alarm = WwiseBank.Fnv1Lower( "CPR0310_02" );

		static RadioSign Same( uint calm, uint wary, uint fight, uint missing ) =>
			new RadioSign { Calls = new[] { calm, wary, fight }, Answers = new[] { calm, wary, fight }, Missing = missing };

		/// <summary>The thirteen call signs: the first squad's 1, 3, 4, 2, 6 and 9, the second's 1, 2, 4, 6, 7 and 10, and the patrol.</summary>
		public static readonly RadioSign[] Signs =
		{
			// These three name the answer after the next one's call
			new RadioSign { Calls = new[] { 0xab3558a5u, 0xbe58fc5cu, 0x40da633au }, Answers = new[] { 0xab3558a4u, 0xbe58fc5du, 0x40da633bu }, Missing = 0xeb26aad4 },
			new RadioSign { Calls = new[] { 0xab3558a4u, 0xbe58fc5du, 0x40da633bu }, Answers = new[] { 0xab3558a7u, 0xbe58fc5eu, 0x40da6338u }, Missing = 0xeb26aad5 },
			new RadioSign { Calls = new[] { 0xab3558a7u, 0xbe58fc5eu, 0x40da6338u }, Answers = new[] { 0xab3558a6u, 0xbe58fc5fu, 0x40da6339u }, Missing = 0xeb26aad6 },
			Same( 0xaa355734, 0xbf58fdc9, 0x41da64ab, 0xec26ac41 ),
			Same( 0xaa355735, 0xbf58fdc8, 0x41da64aa, 0xec26ac40 ),
			Same( 0xaa35573a, 0xbf58fdc7, 0x41da64a5, 0xec26ac4f ),
			Same( 0xaa355732, 0xbf58fdcf, 0x41da64ad, 0xec26ac47 ),
			Same( 0xaa355731, 0xbf58fdcc, 0x41da64ae, 0xec26ac44 ),
			Same( 0xaa355733, 0xbf58fdce, 0x41da64ac, 0xec26ac46 ),
			Same( 0xaa355736, 0xbf58fdcb, 0x41da64a9, 0xec26ac43 ),
			Same( 0xaa355730, 0xbf58fdcd, 0x41da64af, 0xec26ac45 ),
			Same( 0xaa355737, 0xbf58fdca, 0x41da64a8, 0xec26ac42 ),
			Same( 0xaa35573b, 0xbf58fdc6, 0x41da64a4, 0xec26ac4e ),
		};

		/// <summary>The language the post answers in: its soldiers', where it has one.</summary>
		public static VoiceLanguage PostLanguage( VoiceLanguage soldier ) =>
			soldier == VoiceLanguage.Russian || soldier == VoiceLanguage.Afrikaans ? soldier : VoiceLanguage.English;

		/// <summary>The language a soldier's half is in: his own, or English where the game recorded none (children, Ground Zeroes).</summary>
		public static VoiceLanguage SoldierLanguage( VoiceLanguage soldier ) =>
			soldier == VoiceLanguage.Child || soldier == VoiceLanguage.GroundZeroes ? VoiceLanguage.English : soldier;

		/// <summary>The post's speaker in a bank; null when it has none (the women's bank).</summary>
		public static string PostSpeaker( VoiceLanguage language ) => language switch
		{
			VoiceLanguage.Russian => "cp_a_ru", VoiceLanguage.Afrikaans => "cp_a_af", VoiceLanguage.English => "cp_a", _ => null,
		};

		/// <summary>Every line a soldier's voice (or the post's) needs for the calls above.</summary>
		public static HashSet<uint> Needed( bool post )
		{
			var labels = new HashSet<uint>();
			foreach ( var call in Calls.Values ) labels.UnionWith( post ? call.Replies : call.Reports );
			foreach ( var sign in Signs )
			{
				labels.UnionWith( post ? sign.Answers : sign.Calls );
				if ( post ) labels.Add( sign.Missing );
			}
			if ( !post ) return labels;
			labels.UnionWith( Everyone );
			labels.UnionWith( Out );
			labels.Add( Alarm );
			return labels;
		}

		/// <summary>
		/// A soldier's clean recording as it comes over the radio (the post's are recorded so): only the middle of the voice,
		/// driven hard, at a third of the rate. Null when it can't be decoded.
		/// </summary>
		public static VoiceClip OverRadio( VoiceClip clip )
		{
			float[] samples;
			int channels = clip.Channels, rate = clip.Rate;
			if ( !clip.Pcm ) samples = VorbisDecoder.Decode( clip.Data, out channels, out rate );
			else if ( clip.Bits == 16 )
			{
				samples = new float[clip.Data.Length / 2];
				for ( int i = 0; i < samples.Length; i++ ) samples[i] = BitConverter.ToInt16( clip.Data, i * 2 ) / 32768f;
			}
			else return null;
			if ( samples is null || channels < 1 || rate < 8000 ) return null;
			int frames = samples.Length / channels, step = Math.Max( 1, rate / 14000 );
			var mono = new float[frames];
			for ( int i = 0; i < frames; i++ ) mono[i] = samples[i * channels];
			for ( int pass = 0; pass < 2; pass++ )
			{
				Filter( mono, rate, 420f, high: true );
				Filter( mono, rate, 3000f, high: false );
			}
			double power = 0;
			foreach ( var s in mono ) power += s * s;
			float drive = 0.32f / MathF.Max( (float)Math.Sqrt( power / Math.Max( 1, frames ) ), 0.01f );
			int kept = frames / step;
			var pcm = new byte[kept * 2];
			for ( int i = 0; i < kept; i++ )
			{
				short s = (short)( MathF.Tanh( mono[i * step] * drive ) * 0.55f * 32767f );
				pcm[i * 2] = (byte)s;
				pcm[i * 2 + 1] = (byte)( s >> 8 );
			}
			return new VoiceClip { Name = clip.Name + "_radio", Data = pcm, Pcm = true, Channels = 1, Rate = rate / step, Bits = 16, Seconds = clip.Seconds };
		}

		/// <summary>Butterworth, two poles, in place.</summary>
		static void Filter( float[] samples, int rate, float cutoff, bool high )
		{
			float k = MathF.Tan( MathF.PI * cutoff / rate ), norm = 1 / ( 1 + MathF.Sqrt( 2 ) * k + k * k );
			float b0 = ( high ? 1 : k * k ) * norm, b1 = ( high ? -2 : 2 ) * b0, a1 = 2 * ( k * k - 1 ) * norm, a2 = ( 1 - MathF.Sqrt( 2 ) * k + k * k ) * norm;
			float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
			for ( int i = 0; i < samples.Length; i++ )
			{
				float x = samples[i], y = b0 * x + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
				(x2, x1, y2, y1) = (x1, x, y1, y);
				samples[i] = y;
			}
		}
	}
}
