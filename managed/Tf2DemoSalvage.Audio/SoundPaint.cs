using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Audio;

/// <summary>
/// How often the engine's mixer paints, and how much: `S_Update` and `S_Update_Guts` over the device's queue, one call a
/// host frame (finding 118, "the mixer's bottom layer, read"). Each paint is one `MIX_PaintChannels` of output samples,
/// which every channel's mixer is asked to fill.
/// </summary>
/// <remarks>
/// Both clients keep <c>est = est × 0.9 + frametime × 0.1</c> and paint toward <c>est + snd_mixahead</c> of audio ahead
/// of the device. Today's x64 (`0x1800306c0`) paints whole buffers of <see cref="BufferSamples"/> into an XAudio2 queue of
/// <see cref="MostQueued"/>; the 2011 client (`FUN_10185570`, DirectSound `0x1017afa0`) paints up to an end time, at least
/// 512 samples, in chunks of <see cref="OldMostChunk"/>. The device plays at <see cref="OutputRate"/> on the clock it is
/// handed: the XAudio2 queue stops when it is empty, the DirectSound ring plays on.
/// </remarks>
public sealed class SoundPaint
{
    /// <summary>The mixer's rate, `SOUND_DMA_SPEED`.</summary>
    public const int OutputRate = 44100;

    /// <summary>The samples of one x64 paint: `paintedtime + 0x200` (`0x1800306c0`).</summary>
    public const int BufferSamples = 0x200;

    /// <summary>The XAudio2 device's buffer count, `+0x44` (13, `FUN_18002be20`).</summary>
    public const int MostQueued = 13;

    /// <summary>The most output samples one 2011 `MIX_PaintChannels` chunk paints (`FUN_1019a8b0`).</summary>
    public const int OldMostChunk = 0x3fc;

    /// <summary>
    /// The 2011 DirectSound buffer in samples: <c>0x10000</c> bytes (`FUN_1017c8a0`, `0x1017cd5f`) at 16-bit stereo.
    /// *Arithmetic*; the channel count is not read.
    /// </summary>
    public const int OldDeviceSamples = 0x10000 / 4;

    private float _estimate;
    private double _played;

    /// <summary>`paintedtime`: the output samples painted so far.</summary>
    public long Painted { get; private set; }

    /// <summary>Where the device is: the output samples it has played.</summary>
    public long Played => (long)_played;

    /// <summary>The whole state, to compare two clocks: the estimate, the device's position and what is painted.</summary>
    internal (float Estimate, double Played, long Painted) State => (_estimate, _played, Painted);

    /// <summary>Takes another clock's state: a landing's device is where the playthrough's is.</summary>
    /// <param name="other">The clock to match.</param>
    public void CopyFrom(SoundPaint other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _estimate = other._estimate;
        _played = other._played;
        Painted = other.Painted;
    }

    /// <summary>One host frame's `S_Update`: the paints it makes, each a count of output samples, in order.</summary>
    /// <param name="frameSeconds">The frame time `S_Update` averages (`CEngine::GetFrameTime`).</param>
    /// <param name="elapsedSeconds">The device's time since the last call.</param>
    /// <param name="mixahead">`snd_mixahead`.</param>
    /// <param name="oldClient">Whether the 2011 client paints, not today's.</param>
    /// <param name="paints">Cleared, then filled.</param>
    public void Update(float frameSeconds, double elapsedSeconds, float mixahead, bool oldClient, ICollection<int> paints)
    {
        ArgumentNullException.ThrowIfNull(paints);
        paints.Clear();

        _played += Math.Max(0d, elapsedSeconds) * OutputRate;
        _estimate = (_estimate * 0.9f) + (frameSeconds * 0.1f);
        float ahead = _estimate + mixahead;

        if (oldClient)
        {
            PaintOld(ahead, paints);
        }
        else
        {
            // The XAudio2 queue plays only what it was handed.
            _played = Math.Min(_played, Painted);
            PaintBuffers(ahead, paints);
        }
    }

    private void PaintBuffers(float ahead, ICollection<int> paints)
    {
        int queued = (int)((Painted / BufferSamples) - (long)Math.Floor(_played / BufferSamples));
        int count = Buffers(ahead, queued);
        for (int index = 0; index < count; index++)
        {
            paints.Add(BufferSamples);
            Painted += BufferSamples;
        }
    }

    /// <summary>
    /// Whether `S_ExtraUpdate` (<c>I:0x18002ba60</c>) paints: nine tenths of `snd_mixahead` have passed since the last `S_Update` or paint of its
    /// own, or the clock went back.
    /// </summary>
    /// <param name="sinceLast">The seconds since.</param>
    /// <param name="mixahead">`snd_mixahead`.</param>
    /// <returns>Whether it paints.</returns>
    public static bool ExtraDue(float sinceLast, float mixahead) => !(sinceLast > 0f && mixahead * 0.9f > sinceLast);

    /// <summary>How many buffers today's client paints now, to have so much queued (`0x1800306c0`).</summary>
    /// <param name="ahead">The seconds to be ahead of the device by.</param>
    /// <param name="queued">The buffers it holds and has not played.</param>
    /// <returns>The number, never more than it has room for.</returns>
    public static int Buffers(float ahead, int queued)
    {
        float left = ahead - ((queued << 9) * 2.2675737e-05f);

        return left > 0f ? Math.Max(0, Math.Min((int)((left * 86.13281f) + 1f), MostQueued - queued)) : 0;
    }

    private void PaintOld(float ahead, ICollection<int> paints)
    {
        long soundtime = (long)_played;
        long end = soundtime + (int)(OutputRate * ahead);

        if (end <= Painted)
        {
            return;
        }

        long count = end - Painted;
        if ((count & 3) != 0)
        {
            count += 4 - (count & 3);
        }

        if (count - 1 <= 0x1fe)
        {
            count = 0x200;
        }

        end = Painted + count;
        if (end - soundtime > OldDeviceSamples)
        {
            end = soundtime + OldDeviceSamples;
            end += 4 - (end & 3);
        }

        while (Painted < end)
        {
            int chunk = (int)Math.Min(end - Painted, OldMostChunk);
            paints.Add(chunk);
            Painted += chunk;
        }
    }

    /// <summary>
    /// Whether a pass paints a source at <paramref name="rate"/>: `MIX_MixChannelsToPaintbuffer` (x64 `0x18003f7f0`, 2011
    /// `FUN_10199f30`) runs at 11025, 22050 and 44100 only and mixes a channel only at its own rate.
    /// </summary>
    /// <param name="rate">The source's rate.</param>
    /// <returns>True at a pass rate.</returns>
    public static bool Paints(int rate) => rate is 11025 or 22050 or 44100;

    /// <summary>The source samples a pass at <paramref name="rate"/> asks of a paint of <paramref name="outputSamples"/>.</summary>
    /// <param name="rate">A pass rate.</param>
    /// <param name="outputSamples">The paint's output samples.</param>
    /// <returns><c>outputSamples / (44100 / rate)</c>, integer division, as the pass divides.</returns>
    public static int PassSamples(int rate, int outputSamples) => outputSamples / (OutputRate / rate);
}
