using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The engine's client voice path, as TF2's x64 engine.dll runs it, between a packet and the mixer.</summary>
/// <remarks>
/// **Read from the binary, because the SDK has none of it** — <c>voice.cpp</c> is engine code. Every function named here is
/// in the 2026 x64 <c>engine.dll</c>:
///
/// | function | what it is |
/// |---|---|
/// | <c>FUN_1801fa0d0</c> | <c>CClientState::ProcessVoiceData</c> — entity <c>client + 1</c>, then get-or-assign a channel |
/// | <c>FUN_1801fa2b0</c> | <c>ProcessVoiceInit</c> → <c>Voice_Init(codec, rate)</c> (<c>FUN_180058700</c>), which calls <c>Voice_Deinit</c> first |
/// | <c>FUN_180057350</c> | <c>Voice_AssignChannel</c> — a free one of five; resets the buffer, the codec, the gain and the pad |
/// | <c>FUN_1800591d0</c> | <c>CAutoGain::Reset(128, voice_maxgain, voice_avggain, voice_scale)</c> |
/// | <c>FUN_180056eb0</c> | <c>Voice_AddIncomingData</c> — decompress, <c>CAutoGain::ProcessSamples</c>, upsample into the buffer |
/// | <c>FUN_180058fe0</c> | <c>CAutoGain::ProcessSamples</c> |
/// | <c>FUN_180016fd0</c> | the channel buffer's write: on overflow the read point jumps, so the oldest unread samples are lost |
/// | <c>FUN_180002bb0</c> | the five buffers, <c>0xac44</c> bytes each |
/// | <c>FUN_180058090</c> | <c>Voice_Idle</c> — counts each pad down by frame time, starts the channel at zero, ends it when starved |
/// | <c>FUN_180057dc0</c> | <c>Voice_GetOutputData</c> — the mixer's read, with the linear fade over the last <c>voice_fadeouttime</c> |
/// | <c>FUN_18005a670</c> | <c>VoiceSE_StartChannel</c> — the sound: channel <c>8 + index</c>, volume 1, pitch 100, its soundlevel |
/// </remarks>
public sealed class VoiceConformanceTests
{
    // ── CAutoGain ────────────────────────────────────────────────────────────────────────────────

    /// <summary><c>Reset</c> starts the fixed gain at <c>0x80</c>, 1.0, with no ramp, so the first block passes unchanged.</summary>
    [Test]
    public void Process_TheFirstBlock_PassesUnchanged()
    {
        short[] samples = Constant(128, 1000);

        new VoiceAutoGain(scale: 0f).Process(samples);

        samples.ShouldAllBe(sample => sample == 1000);
    }

    /// <summary>
    /// The next gain is <c>min(32767 / (avg + (max - avg) × voice_avggain), voice_maxgain)</c>; a steady 1000 asks 32.767,
    /// capped at 10, and block two ramps to it in steps of <c>(int)(9 / 127 × 128) = 9</c>:
    /// <c>(127 × 9 + 128) × 1000 >> 7 = 9929</c>.
    /// </summary>
    [Test]
    public void Process_TheSecondBlock_RampsTowardTheCappedGain()
    {
        short[] samples = Constant(256, 1000);

        new VoiceAutoGain(scale: 1f).Process(samples);

        (samples[128], samples[255]).ShouldBe(((short)1000, (short)9929));
    }

    /// <summary><c>voice_scale</c> lands twice — <c>cur = next × scale</c> with <c>next</c> already scaled: at 0.5, block three starts at 2.5.</summary>
    [Test]
    public void Process_AtScaleHalf_TheThirdBlockStartsAtTwoAndAHalf()
    {
        short[] samples = Constant(384, 1000);

        new VoiceAutoGain(scale: 0.5f).Process(samples);

        samples[256].ShouldBe((short)2500);
    }

    [Test]
    public void Process_AGainPastFullScale_ClampsToShortRange()
    {
        short[] samples = Constant(384, 20000);

        new VoiceAutoGain(scale: 10f).Process(samples);

        samples[383].ShouldBe(short.MaxValue);
    }

    /// <summary>
    /// **A gain past the int range is <c>CVTTSS2SI</c>'s <c>0x80000000</c>, then a wrapping <c>IMUL</c>.** At scale 1e9 the
    /// fixed gain is <c>int.MinValue</c>, and <c>int.MinValue × 1001</c> wraps to <c>int.MinValue</c> (1001 is odd), which
    /// shifts to −16777216 and clamps to −32768. A saturating cast would give <c>int.MaxValue</c> and the opposite sign.
    /// </summary>
    [Test]
    public void Process_AScaleBeyondTheIntRange_WrapsAsTheEngineDoes()
    {
        short[] samples = Constant(256, 1001);

        new VoiceAutoGain(scale: 1e9f).Process(samples);

        samples[128].ShouldBe(short.MinValue);
    }

    // ── Framing, with no native library ───────────────────────────────────────────────────────────

    [TestCase(0xF8, 0, 480, TestName = "OpusPacketSamples_ACelt20msFrame_Is480")]
    [TestCase(0x08, 0, 480, TestName = "OpusPacketSamples_ASilk20msFrame_Is480")]
    [TestCase(0x80, 0, 60, TestName = "OpusPacketSamples_ACelt2point5msFrame_Is60")]
    [TestCase(0xFB, 3, 1440, TestName = "OpusPacketSamples_ThreeCelt20msFramesByCode3_Are1440")]
    public void OpusPacketSamples_ByToc_IsTheRfcCount(int toc, int count, int expected) =>
        VoiceDecoding.OpusPacketSamples([(byte)toc, (byte)count]).ShouldBe(expected);

    [Test]
    public void Frame_TwoCeltFrames_Are1024SamplesAt22050() =>
        VoiceDecoding.Frame("vaudio_celt", new byte[128]).ShouldBe(new VoiceFraming(VoiceKind.Celt, 22050, 1024));

    /// <summary>`Voice_Init` (`0x180058700`) matches the codec name case-insensitively, so an upper-case name frames alike.</summary>
    [Test]
    public void Frame_AnUpperCaseCodecName_FramesAsTheLowerCase() =>
        VoiceDecoding.Frame("VAUDIO_CELT", new byte[128]).ShouldBe(new VoiceFraming(VoiceKind.Celt, 22050, 1024));

    /// <summary>
    /// `Voice_Init` (engine.dll x64 `0x180058700`) loads `vaudio_celt` for `vaudio_celt_high` and passes quality 4, not 3,
    /// to the encoder and to every channel's decoder (`EDX = EDI` before each `Init` at `0x1800589ce` and `0x1800589f9`);
    /// `vaudio_celt.dll` indexes its mode table by that quality, entry 4 being 44100 Hz, 1024 samples, 128 bytes
    /// (findings/02). So two such frames are 256 bytes and 2048 samples at 44100.
    /// </summary>
    [Test]
    public void Frame_TwoCeltHighFrames_Are2048SamplesAt44100() =>
        VoiceDecoding.Frame("vaudio_celt_high", new byte[256]).ShouldBe(new VoiceFraming(VoiceKind.CeltHigh, 44100, 2048));

    /// <summary>
    /// `Voice_AddIncomingData` (2011 `0x101ac100`, x64 `0x180056eb0`) hands the decoder 0x5800 bytes, and the plugin's
    /// `Decompress` (`0x10011c80`) stops before a frame's 320 bytes would not fit: 70 frames, 11200 samples, of 71.
    /// </summary>
    [Test]
    public void Frame_SeventyOneSpeexFrames_AreCutAtSeventy() =>
        VoiceDecoding.Frame("vaudio_speex", new byte[71 * 28]).ShouldBe(new VoiceFraming(VoiceKind.Speex, 8000, 11200));

    /// <summary>
    /// The CELT plugin's `VoiceCodec_Frame::Decompress` (x64 `vaudio_celt.dll` `0x180001b10`) stops the same way: 0x5800
    /// bytes hold 22 frames of 512 samples, or 11 of 1024 at the high quality.
    /// </summary>
    [TestCase("vaudio_celt", 23 * 64, VoiceKind.Celt, 22050, 22 * 512, TestName = "Frame_TwentyThreeCeltFrames_AreCutAtTwentyTwo")]
    [TestCase("vaudio_celt_high", 12 * 128, VoiceKind.CeltHigh, 44100, 11 * 1024, TestName = "Frame_TwelveCeltHighFrames_AreCutAtEleven")]
    public void Frame_PastTheCeltCap_IsCut(string codec, int bytes, VoiceKind kind, int rate, int samples) =>
        VoiceDecoding.Frame(codec, new byte[bytes]).ShouldBe(new VoiceFraming(kind, rate, samples));

    [Test]
    public void Frame_TwoRawSpeexFrames_Are320SamplesAt8000() =>
        VoiceDecoding.Frame("vaudio_speex", new byte[56]).ShouldBe(new VoiceFraming(VoiceKind.Speex, 8000, 320));

    /// <summary>Steam Voice decodes by its own audio record: SILK under a <c>steam</c> init is still SILK (B441).</summary>
    [TestCase("steam")]
    [TestCase("vaudio_speex")]
    public void Frame_SteamVoiceWithASilkRecord_IsSilkWhateverTheInitSays(string codec) =>
        VoiceDecoding.Frame(codec, SteamSilk(3)).ShouldBe(new VoiceFraming(VoiceKind.Silk, 16000, 960));

    [Test]
    public void Frame_AnUnknownCodec_IsNone() =>
        VoiceDecoding.Frame("vaudio_miles", new byte[56]).Kind.ShouldBe(VoiceKind.None);

    /// <summary>A Steam Voice payload: steamID, a 16 kHz rate record, a SILK record of two-byte frames, its CRC32 tail.</summary>
    internal static byte[] SteamSilk(int frames)
    {
        List<byte> block = [];

        for (int i = 0; i < frames; i++)
        {
            block.AddRange(BitConverter.GetBytes((ushort)2));
            block.AddRange([1, 2]);
        }

        return SteamPayload(0x04, 16000, block);
    }

    /// <summary>
    /// A Steam Voice payload at 24 kHz whose Opus record holds one-byte packets of TOC <c>0xF8</c>: config 31, one 20 ms
    /// frame, 480 samples each (RFC 6716 §3.1).
    /// </summary>
    internal static byte[] SteamOpus(int packets)
    {
        List<byte> block = [];

        for (int i = 0; i < packets; i++)
        {
            block.AddRange(BitConverter.GetBytes((ushort)1));
            block.AddRange(BitConverter.GetBytes((ushort)i));
            block.Add(0xF8);
        }

        return SteamPayload(0x06, 24000, block);
    }

    private static byte[] SteamPayload(byte type, ushort rate, List<byte> block)
    {
        block.AddRange(BitConverter.GetBytes((ushort)0xFFFF));

        List<byte> payload = [.. BitConverter.GetBytes(76561197960265728UL), 0x0B, .. BitConverter.GetBytes(rate)];
        payload.Add(type);
        payload.AddRange(BitConverter.GetBytes((ushort)block.Count));
        payload.AddRange(block);
        payload.AddRange(BitConverter.GetBytes(System.IO.Hashing.Crc32.HashToUInt32([.. payload])));

        return [.. payload];
    }

    private static short[] Constant(int count, short value) => [.. Enumerable.Repeat(value, count)];
}
