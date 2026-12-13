using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>
/// The wave mixer's reads of one voice channel's sound (`CAudioMixerWave::MixDataToDevice_`, x64 `0x18004ddd0`; 2011
/// `FUN_101a0c50`, the same loop), asked by each paint of the whole mixer (<see cref="SoundPaint"/>). A pass at the
/// channel's own rate asks it for <see cref="SoundPaint.PassSamples"/>, split into chunks of at most
/// <see cref="MostPerChunk"/>. Each chunk loads, through `LoadMixBuffer` (`0x18004d900`) and the source's
/// `Voice_GetOutputData`, <c>floor(position + (chunk - 1) × step) + 1 - loaded</c> source samples, where <c>loaded</c>
/// (`+0x14`, `0x18004d870`) starts at -1 and counts what the source returned, and the position (`+0x8`) moves by
/// <c>chunk × step</c>.
/// </summary>
/// <remarks>
/// The step is the channel's pitch, the pass being at the source's own rate (finding 118, "the mixer's bottom layer"). A
/// voice plays at pitch 100 and a plain demo's pitch factor is 1, so the step is exactly 1: the first read asks for one
/// more than the pass, every later read for the pass's count.
/// </remarks>
public sealed class VoiceMixer
{
    /// <summary>The most samples one pass of the mixer's loop paints: `0x3fc` (x64 `0x18004ddd0`, 2011 `0x101a0d27`).</summary>
    public const int MostPerChunk = 0x3fc;

    private long _position;
    private int _loaded = -1;

    /// <summary>One pass's paint of the channel: its reads, appended to <paramref name="into"/> from 0.</summary>
    /// <param name="channels">The channels.</param>
    /// <param name="channel">The voice channel.</param>
    /// <param name="passSamples">The pass's samples, at the channel's rate.</param>
    /// <param name="fadeSeconds">`voice_fadeouttime`.</param>
    /// <param name="into">The buffer, grown as needed.</param>
    /// <returns>The source samples the reads returned, in order at the start of <paramref name="into"/>.</returns>
    public int Paint(VoiceChannels channels, int channel, int passSamples, float fadeSeconds, ref short[] into)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(into);

        int total = 0;

        for (int left = passSamples; left > 0;)
        {
            int chunk = Math.Min(left, MostPerChunk);
            // floor(position + (chunk - 1) × step) + 1 - loaded, at a step of 1.
            int asked = (int)(_position + chunk - _loaded);

            if (into.Length < total + asked)
            {
                Array.Resize(ref into, total + asked);
            }

            int got = channels.Read(channel, into.AsSpan(total, asked), fadeSeconds);
            _loaded += got;
            total += got;
            _position += chunk;
            left -= chunk;
        }

        return total;
    }
}
