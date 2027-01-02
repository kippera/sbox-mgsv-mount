using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FoxEngine.Formats;

/// <summary>
/// VOICE=1: the soldier voice pipeline as the mount runs it (<see cref="VoiceBank"/>): finds the Vorbis codebook library
/// in the game executable (read only), reads each language bank, resolves every callout label for the four speakers and
/// rebuilds each line into Ogg Vorbis (plain PCM lines stay PCM). Reports what resolved per language and callout.
/// VOICE_OUT=dir writes each distinct line as .ogg (PCM lines as .wav; ffmpeg turns the .ogg
/// files into .wav for listening). VOICE_LANG=russian,... limits the languages. A bank that is missing is a note; a line that fails to
/// rebuild is a failure. Returns the number of failures.
/// </summary>
public static class VoiceProbe
{
	public static int Run( string game, FileIndex index, NameDictionary names )
	{
		if ( Environment.GetEnvironmentVariable( "VOICE" ) != "1" ) return 0;
		if ( game != "tpp" && game != "gz" ) return 0;
		bool gz = game == "gz";
		string outDir = Environment.GetEnvironmentVariable( "VOICE_OUT" );
		string only = Environment.GetEnvironmentVariable( "VOICE_LANG" );

		var watch = Stopwatch.StartNew();
		string exe = Path.Combine( Program.GameDir( game ), VoiceLines.Executable( gz ) );
		WwiseCodebooks books = null;
		try
		{
			using var stream = File.OpenRead( exe );
			var blob = WwiseCodebooks.Find( stream, out long offset );
			if ( blob != null ) books = new WwiseCodebooks( blob );
			Console.WriteLine( $"{game}: voice: codebooks {( books == null ? "NOT FOUND" : $"at 0x{offset:x} ({books.Offsets[^1]} bytes, {books.Offsets.Length - 1} books)" )} in {Path.GetFileName( exe )} ({watch.ElapsedMilliseconds} ms)" );
		}
		catch ( Exception e ) { Console.WriteLine( $"{game}: voice: ! can't read {exe}: {e.Message}" ); }
		if ( books == null ) return 1;

		int failures = 0;
		foreach ( var language in VoiceLines.Languages( gz ) )
		{
			if ( only != null && !only.Split( ',' ).Any( l => l.Equals( language.ToString(), StringComparison.OrdinalIgnoreCase ) ) ) continue;
			string path = VoiceLines.BankPath( language );
			if ( !index.TryGet( path, out var location ) ) { Console.WriteLine( $"{game}: voice: {language}: note: no {path}" ); continue; }
			watch.Restart();
			var bytes = location.Read();
			long readMs = watch.ElapsedMilliseconds;
			var bank = VoiceBank.Build( language, bytes, books );
			Console.WriteLine( $"{game}: voice: {language}: {path} {bytes.Length / 1048576.0:F1} MB read in {readMs} ms, built in {watch.ElapsedMilliseconds - readMs} ms; "
				+ $"labels resolved {bank.Resolved}, not in the tree {bank.Missing}, no playable line {bank.Failed}, takes not in the bank (skipped) {bank.SkippedTakes}; clips {bank.Bytes / 1024} KB" );
			foreach ( var problem in bank.Problems.Take( 20 ) ) Console.WriteLine( $"{game}: voice: {language}: ! {problem}" );
			failures += bank.Problems.Count;
			foreach ( var line in bank.RadioMissing ) Console.WriteLine( $"{game}: voice: {language}: ! radio line {line} missing" );
			failures += bank.RadioMissing.Count;
			foreach ( var line in bank.TalkMissing ) Console.WriteLine( $"{game}: voice: {language}: ! line {line} missing" );
			failures += bank.TalkMissing.Count;
			if ( bank.TalkCount > 0 ) Console.WriteLine( $"{game}: voice: {language}: at ease: {bank.TalkCount} lines, {bank.TalkClips.Sum( c => c.Seconds ):F0} s, {bank.TalkClips.Sum( c => (long)c.Data.Length ) / 1024} KB" );
			var radio = bank.RadioClips.Distinct().ToList();
			if ( radio.Count > 0 )
			{
				watch.Restart();
				// A few soldiers' lines as you hear them from afar
				var tuned = radio.Where( c => c.Name.StartsWith( "ene_" ) ).Take( 12 ).Select( RadioLines.OverRadio ).ToList();
				if ( tuned.Any( c => c == null || c.Data.Length < 1000 ) ) { failures++; Console.WriteLine( $"{game}: voice: {language}: ! a radio line can't be tuned" ); }
				Console.WriteLine( $"{game}: voice: {language}: radio: {bank.RadioCount} lines, {radio.Count} takes, {radio.Sum( c => (long)c.Data.Length ) / 1024} KB; tuned in {watch.ElapsedMilliseconds / 12.0:F1} ms each" );
				if ( outDir != null ) foreach ( var clip in radio.Take( 400 ).Concat( tuned.Where( c => c != null ) ) ) Write( outDir, $"{game}_{language}_radio_{clip.Name}", clip );
			}
			int pcm = 0, vorbis = 0;
			var written = new System.Collections.Generic.HashSet<VoiceClip>();
			for ( int voice = 0; voice < 4; voice++ )
				foreach ( var callout in VoiceLines.Table.Keys )
				{
					var labels = bank.Labels( voice, callout );
					var table = VoiceLines.Table[callout];
					if ( voice == 0 || labels.All( l => l.Count == 0 ) )
						Console.WriteLine( $"{game}: voice: {language} {VoiceLines.Speaker( language, voice )} {callout,-14} "
							+ string.Join( " ", labels.Select( ( l, i ) => $"{table[i].Label}:{l.Count}" ) ) );
					foreach ( var clip in labels.SelectMany( l => l ) )
					{
						if ( !written.Add( clip ) ) continue;
						if ( clip.Pcm ) pcm++; else vorbis++;
						if ( outDir != null ) Write( outDir, $"{game}_{language}_{callout}_{clip.Name}", clip );
					}
				}
			Console.WriteLine( $"{game}: voice: {language}: {vorbis} Vorbis and {pcm} PCM lines decoded" );
		}
		return failures;
	}

	static void Write( string dir, string name, VoiceClip clip )
	{
		Directory.CreateDirectory( dir );
		string stem = Path.Combine( dir, name );
		if ( clip.Pcm )
		{
			using var w = new BinaryWriter( File.Create( stem + ".wav" ) );
			int blockAlign = clip.Channels * clip.Bits / 8;
			w.Write( 0x46464952 ); w.Write( 36 + clip.Data.Length ); w.Write( 0x45564157 );
			w.Write( 0x20746D66 ); w.Write( 16 ); w.Write( (short)1 ); w.Write( (short)clip.Channels ); w.Write( clip.Rate );
			w.Write( clip.Rate * blockAlign ); w.Write( (short)blockAlign ); w.Write( (short)clip.Bits );
			w.Write( 0x61746164 ); w.Write( clip.Data.Length ); w.Write( clip.Data );
			return;
		}
		File.WriteAllBytes( stem + ".ogg", clip.Data );
	}
}
