using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// The RIFF chunks and format codes Valve declares, against the ones this reader handles.
/// </summary>
/// <remarks>
/// **`public/tier2/riff.h` is published, so none of this is guesswork.** It names the chunk
/// identifiers — including two of Valve's own, <c>VDAT</c> and <c>PADD</c> — and the four format
/// codes.
///
/// **Measured before writing the reader** (`SoundFormatProbe`), across both shipped sound archives,
/// 15,958 entries:
///
/// | | count | share |
/// |---|---|---|
/// | <c>.mp3</c> | 13,140 | 82% |
/// | <c>.wav</c> | 2,817 | 18% |
///
/// and of the WAVs, **2,815 plain PCM against 2 ADPCM**. So the WAV reader is a chunk walk and a
/// copy, and ADPCM is a case to REPORT rather than one to implement now — the whole hazard in this
/// area is a sound that silently does not play.
///
/// **Measuring one archive would have got that backwards**: `tf2_sound_misc` alone reads 2,757 WAV
/// to 472 MP3, which says MP3 is a corner. The voice archive is what inverts it.
/// </remarks>
public sealed class RiffConformanceTests
{
    private const string Riff = "src/public/tier2/riff.h";

    /// <remarks>
    /// Only this test reads the SDK. The rest are hand-built files, and ignoring them with it — as a
    /// fixture-wide [SetUp] once did — left RiffWave uncovered on the mutation box, which has no SDK (B217).
    /// </remarks>
    [Test]
    public void FormatCodes_TheOnesValveDeclares_AreTheOnesThisReaderNames()
    {
        if (!SourceSdk.Available)
        {
            Assert.Ignore(SourceSdk.Missing);
        }

        Dictionary<string, int> declared = Declared();

        // The control: four codes, so a pattern that matched nothing cannot pass.
        declared.Count.ShouldBeGreaterThanOrEqualTo(4, "riff.h declares four WAVE_FORMAT_ codes");

        declared["WAVE_FORMAT_PCM"].ShouldBe((int)WaveFormat.Pcm);
        declared["WAVE_FORMAT_ADPCM"].ShouldBe((int)WaveFormat.Adpcm);
        declared["WAVE_FORMAT_XBOX_ADPCM"].ShouldBe((int)WaveFormat.XboxAdpcm);
        declared["WAVE_FORMAT_XMA"].ShouldBe((int)WaveFormat.Xma);
    }

    [Test]
    public void Read_APcmFile_YieldsItsFormatAndSamples()
    {
        // A minimal well-formed PCM file: 16-bit mono at 44,100, two samples.
        byte[] wave = Wave(
            format: (int)WaveFormat.Pcm, channels: 1, rate: 44100, bits: 16,
            data: [0x01, 0x00, 0xFF, 0x7F]);

        RiffWave read = RiffWave.Read(wave).ShouldNotBeNull();

        read.Format.ShouldBe(WaveFormat.Pcm);
        read.Channels.ShouldBe(1);
        read.SampleRate.ShouldBe(44100);
        read.BitsPerSample.ShouldBe(16);
        read.Data.Length.ShouldBe(4);
    }

    [Test]
    public void Read_AChunkBeforeTheFormat_IsWalkedRatherThanAssumed()
    {
        // **Valve ships files with their own chunks in them**, and riff.h names two: VDAT and PADD.
        // A reader that takes the format at offset 20 on faith reads whichever chunk happens to be
        // first and gets a plausible wrong answer — a sample rate of nonsense plays at the wrong
        // speed rather than failing.
        byte[] wave = Wave(
            format: (int)WaveFormat.Pcm, channels: 2, rate: 22050, bits: 16,
            data: [0, 0, 0, 0],
            leading: ("PADD"u8.ToArray(), [0xAA, 0xBB, 0xCC, 0xDD]));

        RiffWave read = RiffWave.Read(wave).ShouldNotBeNull();

        read.SampleRate.ShouldBe(22050, "the format chunk was found past the leading one");
        read.Channels.ShouldBe(2);
    }

    [Test]
    public void Read_AnOddSizedChunk_IsFollowedByItsPadByte()
    {
        // RIFF chunks are word-aligned: an odd size carries a pad byte that the size does NOT
        // count. A reader that skips `size` alone lands one byte early on every subsequent chunk
        // and reads garbage — and since it usually lands mid-chunk rather than off the end, it
        // fails as a wrong number rather than as an exception.
        byte[] wave = Wave(
            format: (int)WaveFormat.Pcm, channels: 1, rate: 11025, bits: 8,
            data: [0x40],
            leading: ("VDAT"u8.ToArray(), [0x01, 0x02, 0x03]));

        RiffWave read = RiffWave.Read(wave).ShouldNotBeNull();

        read.SampleRate.ShouldBe(11025);
        read.Data.Length.ShouldBe(1);
    }

    /// <summary>
    /// A <c>VDAT</c> sentence's <c>OPTIONS { voice_duck 1 }</c> makes the wave a voice source (B719): the shape
    /// <c>sound/vo/taunts/scout/scout_motorcycle_03.wav</c> ships, one of four TF2 waves whose cached sentence says so.
    /// </summary>
    /// <remarks>
    /// <c>CAudioSourceWave::IsVoiceSource</c> (engine.dll <c>0x180053f10</c>, vtable slot <c>+0x30</c>) is
    /// <c>GetSentence() &amp;&amp; sentence-&gt;m_bShouldVoiceDuck</c> (<c>+0x76</c>), which <c>CSentence::ParseOptions</c>
    /// sets from <c>voice_duck</c>'s <c>atoi</c> (<c>sentence.cpp:655-657</c>), inside a <c>VERSION 1.0</c> chunk
    /// (<c>InitFromBuffer</c>, <c>:1058-1065</c>).
    /// </remarks>
    [TestCase("VERSION 1.0\nPLAINTEXT\n{\nBoom! Up on one wheeel.\n}\nWORDS\n{\nWORD Boom 0.019 0.415\n{\n98 b 0.019 0.050 1\n}\n}\nEMPHASIS\n{\n}\nOPTIONS\n{\nvoice_duck 1\n}\n", true)]
    [TestCase("VERSION 1.0\nWORDS\n{\nWORD voice_duck 0.0 0.1\n{\n}\n}\nOPTIONS\n{\nvoice_duck 0\n}\n", false)]
    [TestCase("VERSION 1.0\nOPTIONS\n{\nchecksum 7\nvoice_duck 2\n}\n", true)]
    [TestCase("VERSION 2.0\nOPTIONS\n{\nvoice_duck 1\n}\n", false)]
    [TestCase("OPTIONS\n{\nvoice_duck 1\n}\n", false)]

    // Hostile and truncated, each with what the engine's parser leaves (sentence.cpp:637-716, :1049-1072).
    [TestCase("VERSION", false)]
    [TestCase("VERS", false)]
    [TestCase("VERSION 1.0\nOPTIONS\n{\nvoice_duck 1", true)]
    [TestCase("VERSION 1.0\n}\nOPTIONS\n{\nvoice_duck 1\n}\n", false)]
    [TestCase("VERSION 1.0\nOPTIONS\n{\nvoice_duck 1\nvoice_duck", false)]
    [TestCase("VERSION 1.0\nOPTIONS\nvoice_duck 1\n}\n", false)]
    // PLAINTEXT ends at its first `}`; the second is read as the next section and ends the sentence (:458, :683).
    [TestCase("VERSION 1.0\nPLAINTEXT\n{\n{\n}\n}\nOPTIONS\n{\nvoice_duck 1\n}\n", false)]

    // A phrase is read raw by its length, so braces inside it are text (:612-625).
    [TestCase("VERSION 1.0\nCLOSECAPTION\n{\nenglish\n{\nPHRASE char 3 } } 0.1 0.2\n}\n}\nOPTIONS\n{\nvoice_duck 1\n}\n", true)]

    // A length past 4,096 leaves the phrase loop, and the language's `}` closes the whole section (:615-619).
    [TestCase("VERSION 1.0\nCLOSECAPTION\n{\nenglish\n{\nPHRASE char 5000\n}\n}\nOPTIONS\n{\nvoice_duck 1\n}\n", false)]

    // A phrase longer than what is left fails the read, and nothing after it is read.
    [TestCase("VERSION 1.0\nCLOSECAPTION\n{\nenglish\n{\nPHRASE char 4000 x", false)]
    [TestCase("VERSION 1.0\nOPTIONS\n{\nvoice_duck 1\n}\n\0\0\0", true)]
    [TestCase("VERSION 1.0\n\0\nOPTIONS\n{\nvoice_duck 1\n}\n", false)]

    // A NUL ends a token and every read after it (utlbuffer.cpp:509, :658-661): the later 0 is never read.
    [TestCase("VERSION 1.0\nOPTIONS\n{\nvoice_duck 1\0 voice_duck 0\n}\n", true)]

    // atof and atoi read a leading number and ignore the rest.
    [TestCase("VERSION 1.0abc\nOPTIONS\n{\nvoice_duck 1\n}\n", true)]
    [TestCase("VERSION 1.0\nOPTIONS\n{\nvoice_duck 1abc\n}\n", true)]
    [TestCase("VERSION 1.0\nOPTIONS\n{\nvoice_duck abc\n}\n", false)]
    [TestCase("VERSION 1.0\nOPTIONS\n{\nvoice_duck -3\n}\n", true)]
    public void Read_AVdatSentence_IsAVoiceSourceOnlyWhenItsOptionsSayVoiceDuck(string sentence, bool expected)
    {
        byte[] wave = Wave(
            format: (int)WaveFormat.Pcm, channels: 1, rate: 22050, bits: 16,
            data: [0, 0],
            leading: ("VDAT"u8.ToArray(), System.Text.Encoding.ASCII.GetBytes(sentence)));

        RiffWave.Read(wave).ShouldNotBeNull().VoiceDuck.ShouldBe(expected);
        SoundSampleReader.Read(wave).Sample.ShouldNotBeNull().IsVoiceSource.ShouldBe(expected);
    }

    /// <summary>`CAudioSourceWave::GetSentence` (vtable +0x88) answers for any sentence its file holds, voice or not (B1023).</summary>
    [TestCase("VERSION 1.0\nPLAINTEXT\n{\nBoom!\n}\n", 16, true)]
    [TestCase("VERSION 1.0\nPLAINTEXT\n{\nBoom!\n}\n", 8, true)]
    [TestCase("VERSION 2.0\nPLAINTEXT\n{\nBoom!\n}\n", 16, false)]
    [TestCase(null, 16, false)]
    public void Read_AWaveWithAValidSentence_HasOne(string? sentence, int bits, bool expected)
    {
        byte[] wave = Wave(
            format: (int)WaveFormat.Pcm, channels: 1, rate: 22050, bits: bits,
            data: [0, 0],
            leading: sentence is null ? null : ("VDAT"u8.ToArray(), System.Text.Encoding.ASCII.GetBytes(sentence)));

        SoundSampleReader.Read(wave).Sample.ShouldNotBeNull().HasSentence.ShouldBe(expected);
    }

    [Test]
    public void VoiceDuck_A64MbVdat_IsScannedWithoutAllocating()
    {
        // 64 MB of one unbroken token after the options, then the flag: a reader that materialises the chunk as
        // strings allocates at least as much again.
        byte[] head = System.Text.Encoding.ASCII.GetBytes("VERSION 1.0\nPLAINTEXT\n{\n");
        byte[] tail = System.Text.Encoding.ASCII.GetBytes("\n}\nOPTIONS\n{\nvoice_duck 1\n}\n");
        byte[] chunk = new byte[head.Length + (64 << 20) + tail.Length];
        head.CopyTo(chunk, 0);
        chunk.AsSpan(head.Length, 64 << 20).Fill((byte)'x');
        tail.CopyTo(chunk, chunk.Length - tail.Length);

        long before = GC.GetAllocatedBytesForCurrentThread();
        bool duck = VdatSentence.VoiceDuck(chunk);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        duck.ShouldBeTrue();
        allocated.ShouldBe(0L, "the scan reads the chunk in place");
    }

    [Test]
    public void VoiceDuck_AMillionUnclosedBraces_EndsWithoutThrowing()
    {
        // PLAINTEXT never closed: the engine's loop would spin at the end of the buffer; this stops there.
        byte[] chunk = System.Text.Encoding.ASCII.GetBytes(
            new System.Text.StringBuilder("VERSION 1.0\nPLAINTEXT\n{\n").Insert(24, "{\n", 1_000_000).ToString());

        VdatSentence.VoiceDuck(chunk).ShouldBeFalse();
    }

    [Test]
    public void Read_AWaveWithNoVdat_IsNotAVoiceSource()
    {
        byte[] wave = Wave(format: (int)WaveFormat.Pcm, channels: 1, rate: 22050, bits: 16, data: [0, 0]);

        SoundSampleReader.Read(wave).Sample.ShouldNotBeNull().IsVoiceSource.ShouldBeFalse();
    }

    [Test]
    public void Read_AnAdpcmFile_IsReportedRatherThanDecodedOrSkipped()
    {
        // **Two files in the whole game, and they still must not be silent-by-omission.** The
        // format is surfaced so a caller can say "this one is ADPCM and is not supported yet"
        // rather than playing nothing and reporting nothing — the failure this whole area is prone
        // to (docs/memory/decode-must-be-total.md).
        byte[] wave = Wave(
            format: (int)WaveFormat.Adpcm, channels: 1, rate: 22050, bits: 4, data: [0x11, 0x22]);

        RiffWave read = RiffWave.Read(wave).ShouldNotBeNull();

        read.Format.ShouldBe(WaveFormat.Adpcm);
        read.IsPcm.ShouldBeFalse("a caller must be able to tell this apart without guessing");
    }

    [TestCase("RIFX")]
    [TestCase("RIFF")]
    public void Read_SomethingThatIsNotAWave_ReturnsNullRatherThanThrowing(string stamp)
    {
        // Hostile input: a VPK path may hold anything, and a malformed file must not take down the
        // sound pass. Null is "cannot be played", which the caller can report.
        byte[] bytes = new byte[64];
        System.Text.Encoding.ASCII.GetBytes(stamp).CopyTo(bytes, 0);
        System.Text.Encoding.ASCII.GetBytes("NOPE").CopyTo(bytes, 8);

        RiffWave.Read(bytes).ShouldBeNull();
    }

    [TestCase(0)]
    [TestCase(11)]
    [TestCase(43)]
    public void Read_ATruncatedFile_ReturnsNullRatherThanThrowing(int length)
    {
        RiffWave.Read(new byte[length]).ShouldBeNull();
    }

    [Test]
    public void Read_AChunkClaimingMoreThanTheFile_ReturnsNullRatherThanReadingPastIt()
    {
        // The classic: a length field a stranger controls. It must bound the read rather than the
        // buffer bounding it by throwing.
        byte[] wave = Wave(
            format: (int)WaveFormat.Pcm, channels: 1, rate: 44100, bits: 16, data: [0, 0]);

        // Rewrite the data chunk's size to something far past the end.
        int dataAt = wave.Length - 10;
        BitConverter.GetBytes(int.MaxValue).CopyTo(wave, dataAt + 4);

        RiffWave.Read(wave).ShouldBeNull();
    }

    [Test]
    public void Read_JunkAfterTheDataChunk_DoesNotDiscardTheAudio()
    {
        // **Found by running the reader over every shipped WAV, not by thinking about it.** One
        // file of 2,756 was refused: sound/player/taunt_eng_swoosh.wav, which carries a valid
        // `fmt ` and `data` and then LIST, bext and an `FLLR` filler chunk, after which the ids
        // read as `filr`, `ilrl` and four zero bytes — an authoring tool's padding.
        //
        // Refusing the file threw away audio already read correctly. The engine plays it.
        byte[] wave = Wave(
            format: (int)WaveFormat.Pcm, channels: 1, rate: 44100, bits: 16, data: [1, 2, 3, 4]);

        byte[] withJunk = new byte[wave.Length + 16];
        wave.CopyTo(withJunk, 0);

        // A chunk claiming far more than remains — the shape the real file ends with.
        "JUNK"u8.ToArray().CopyTo(withJunk, wave.Length);
        BitConverter.GetBytes(int.MaxValue).CopyTo(withJunk, wave.Length + 4);

        RiffWave read = RiffWave.Read(withJunk).ShouldNotBeNull(
            "the format and data were both read before the junk, so the file is playable");

        read.SampleRate.ShouldBe(44100);
        read.Data.Length.ShouldBe(4);
    }

    [Test]
    public void Read_EveryShippedWav_IsReadWithNoFailures()
    {
        // **The assertion the fixtures cannot make.** Every test above feeds this reader a file
        // this test wrote; agreeing with itself proves the two match, not that either matches what
        // TF2 ships. `docs/memory/output-level-assertion-or-it-is-not-done.md` is explicit that one
        // assertion against real data is the only one that can fail when the model is wrong.
        //
        // And the standard is totality, not a majority: the engine reads every one of these without
        // complaint, so a file this reader cannot open is our defect
        // (`docs/memory/decode-must-be-total.md`).
        if (GameFolder is not { } tf)
        {
            Assert.Ignore("Team Fortress 2 is not installed; set TF2_FOLDER to run this.");
            return;
        }

        string directory = Path.Combine(tf, "tf2_sound_misc_dir.vpk");

        if (!File.Exists(directory))
        {
            Assert.Ignore($"{directory} is not present.");
            return;
        }

        VpkArchive archive = VpkArchive.Open(directory);

        int read = 0;
        int pcm = 0;
        List<string> refused = [];
        Dictionary<int, int> rates = [];

        foreach (string path in archive.Paths)
        {
            if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (archive.ReadFile(path) is not { } bytes)
            {
                continue;
            }

            if (RiffWave.Read(bytes) is not { } wave)
            {
                if (refused.Count < 10)
                {
                    refused.Add(path);
                }

                continue;
            }

            read++;
            rates[wave.SampleRate] = rates.GetValueOrDefault(wave.SampleRate) + 1;

            if (wave.IsPcm)
            {
                pcm++;
            }

            // Every field has to be usable, not merely present. A channel count of zero or a rate
            // of zero would sail through a "did it parse" check and divide by zero downstream.
            wave.Channels.ShouldBeInRange(1, 8, path);
            wave.SampleRate.ShouldBeInRange(8000, 48000, path);
            wave.Data.Length.ShouldBeGreaterThan(0, path);
        }

        TestContext.Out.WriteLine($"wavs read: {read}, pcm: {pcm}, refused: {refused.Count}");

        foreach ((int rate, int count) in rates)
        {
            TestContext.Out.WriteLine($"  {rate} Hz  {count}");
        }

        read.ShouldBeGreaterThan(2000, "the archive should hold thousands of wavs to read");

        refused.ShouldBeEmpty(
            "the engine opens every one of these, so a file this reader refuses is our defect: "
            + string.Join(", ", refused));
    }

    /// <summary>Where the game is, when it is installed.</summary>
    private static string? GameFolder => GameInstall.Root;

    /// <summary>Builds a minimal RIFF/WAVE file, optionally with a chunk before the format.</summary>
    /// <remarks>
    /// Authored from <c>riff.h</c> and the RIFF specification rather than from this project's
    /// reader, which is the distinction <c>docs/memory/fixtures-are-the-weak-point.md#put-the-real-file-in-the-fixture</c>
    /// draws: a synthetic fixture is fine, sourcing it from our own code is not. It also reaches
    /// cases no shipped file contains — an odd-sized chunk, a length past the end.
    /// </remarks>
    private static byte[] Wave(
        int format, int channels, int rate, int bits, byte[] data,
        (byte[] Id, byte[] Body)? leading = null)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);

        writer.Write("RIFF"u8);
        writer.Write(0);                 // patched below
        writer.Write("WAVE"u8);

        if (leading is { } extra)
        {
            writer.Write(extra.Id);
            writer.Write(extra.Body.Length);
            writer.Write(extra.Body);

            if (extra.Body.Length % 2 != 0)
            {
                writer.Write((byte)0);   // the pad byte the size does not count
            }
        }

        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)format);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * bits / 8);   // byte rate
        writer.Write((short)(channels * bits / 8)); // block align
        writer.Write((short)bits);

        writer.Write("data"u8);
        writer.Write(data.Length);
        writer.Write(data);

        writer.Flush();
        byte[] bytes = stream.ToArray();

        BitConverter.GetBytes(bytes.Length - 8).CopyTo(bytes, 4);

        return bytes;
    }

    /// <summary>The <c>WAVE_FORMAT_</c> codes riff.h declares.</summary>
    private static Dictionary<string, int> Declared()
    {
        Dictionary<string, int> found = [];

        foreach (Match match in Regex.Matches(
            Sdk(),
            @"#define\s+(?<name>WAVE_FORMAT_\w+)\s+(?<value>0x[0-9A-Fa-f]+)",
            RegexOptions.None,
            TimeSpan.FromSeconds(5)))
        {
            found[match.Groups["name"].Value] =
                Convert.ToInt32(match.Groups["value"].Value[2..], 16);
        }

        return found;
    }

    /// <summary>Reads riff.h, or fails loudly.</summary>
    private static string Sdk() =>
        SourceSdk.Text(Riff) ?? throw new InvalidOperationException($"{Riff} is missing from the SDK");
}
