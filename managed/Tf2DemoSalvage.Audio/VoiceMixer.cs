using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>
/// The wave mixer's reads of one voice channel's sound, a chunk at a time (`CAudioMixerWave::MixDataToDevice_`, x64
/// `0x18004ddd0`; 2011 `FUN_101a0c50`, the same loop). A paint of <c>n</c> output samples is split into chunks of at most
/// <see cref="MostPerChunk"/>. Each chunk loads, through `LoadMixBuffer` (`0x18004d900`) and the source's
/// `Voice_GetOutputData`, <c>floor(position + (chunk - 1) × step) + 1 - loaded</c> source samples, where <c>loaded</c>
/// (`+0x14`, `0x18004d870`) starts at -1 and counts what the source returned, and the position (`+0x8`) moves by
/// <c>chunk × step</c>. The step is the source's rate over <see cref="OutputRate"/>, as a 28-bit fixed-point fraction.
/// </summary>
/// <remarks>
/// x64 truncates the step to its fixed point (`(uint)(step × 2^28)`); the 2011 `FUN_101a0830` rounds. They agree at every
/// rate whose step is a multiple of 2^-28, the 2011 client's 11025 among them (a step of 0.25). The 14-bit variant is
/// taken only for a non-integer pitch, and a voice plays at a pitch of 1.
/// </remarks>
public sealed class VoiceMixer
{
    /// <summary>The mixer's rate: the paint buffer's, `SOUND_DMA_SPEED` (published SDK `sound.h`).</summary>
    public const int OutputRate = 44100;

    /// <summary>The most output samples one pass of the mixer's loop paints: `0x3fc` (x64 `0x18004ddd0`, 2011 `0x101a0d27`).</summary>
    public const int MostPerChunk = 0x3fc;

    private const double FixedOne = 268435456.0;

    private double _position;
    private int _loaded = -1;

    /// <summary>Paints <paramref name="outputSamples"/> of the mixer's time: the channel's reads, appended to <paramref name="into"/> from 0.</summary>
    /// <param name="channels">The channels.</param>
    /// <param name="channel">The voice channel.</param>
    /// <param name="outputSamples">Output samples to paint.</param>
    /// <param name="fadeSeconds">`voice_fadeouttime`.</param>
    /// <param name="into">The buffer, grown as needed.</param>
    /// <returns>The source samples the reads returned, in order at the start of <paramref name="into"/>.</returns>
    public int Paint(VoiceChannels channels, int channel, int outputSamples, float fadeSeconds, ref short[] into)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(into);

        ulong step = (uint)(channels.RateOf(channel) / (double)OutputRate * FixedOne);
        int total = 0;

        for (int left = outputSamples; left > 0;)
        {
            int chunk = Math.Min(left, MostPerChunk);
            double end = (long)((ulong)(chunk - 1) * step) / FixedOne + _position;
            int asked = (int)Math.Floor(end) + 1 - _loaded;

            if (into.Length < total + asked)
            {
                Array.Resize(ref into, total + asked);
            }

            int got = channels.Read(channel, into.AsSpan(total, asked), fadeSeconds);
            _loaded += got;
            total += got;
            _position += (long)((ulong)chunk * step) / FixedOne;
            left -= chunk;
        }

        return total;
    }
}
