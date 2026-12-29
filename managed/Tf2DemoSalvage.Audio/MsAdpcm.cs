using System;
using System.Buffers.Binary;

namespace Tf2DemoSalvage.Audio;

/// <summary>
/// Microsoft ADPCM to 16-bit samples, as TF2's own mixer unpacks it (B1204).
/// </summary>
/// <remarks>
/// Read in TF2's `engine.dll`: mono at `0x18004f880`, stereo at `0x18004faf0`, its two tables at `0x1804630d0` and `0x180463110`.
/// <code>
/// block          a predictor's index, a step and the two samples before, each once a channel; then four bits a sample, the high four first
/// first out      the older sample, then the newer
/// each four      sample = ( newer * c1 + older * c2 >> 8 ) + step * signed four, held to 16 bits
///                step   = step * table >> 8, at least 16
/// a short block  ( its bytes - block align ) * 2 / channels + samples a block
/// </code>
/// </remarks>
internal static class MsAdpcm
{
    /// <summary>How a step grows by the four bits it was used with: `0x180463110`.</summary>
    private static readonly int[] StepScale = [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];

    /// <summary>Unpacks a file's samples.</summary>
    /// <param name="format">The <c>fmt </c> chunk: `ADPCMWAVEFORMAT`, its predictors' coefficients at the end.</param>
    /// <param name="channels">One or two.</param>
    /// <param name="data">The <c>data</c> chunk.</param>
    /// <returns>The samples, a frame's channels together; or null for a header that cannot be unpacked by, where the engine would read past it.</returns>
    public static short[]? Decode(ReadOnlySpan<byte> format, int channels, ReadOnlySpan<byte> data)
    {
        const int CoefficientsAt = 22;
        int header = 7 * channels;

        if (format.Length < CoefficientsAt)
        {
            return null;
        }

        int blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(format[12..]);
        int blockFrames = BinaryPrimitives.ReadUInt16LittleEndian(format[18..]);
        ReadOnlySpan<byte> coefficients = format[CoefficientsAt..];

        if (blockAlign < header || blockFrames < 2 || blockFrames > ((blockAlign - header) * 2 / channels) + 2)
        {
            return null;
        }

        int last = data.Length % blockAlign;
        int lastFrames = last < header ? 0 : Math.Max(2, FramesOf(last));
        short[] samples = new short[((data.Length / blockAlign * blockFrames) + lastFrames) * channels];
        int at = 0;
        Span<int> coefficient1 = stackalloc int[2], coefficient2 = stackalloc int[2], step = stackalloc int[2];
        Span<int> newer = stackalloc int[2], older = stackalloc int[2];

        while (at < samples.Length)
        {
            ReadOnlySpan<byte> block = data[..Math.Min(blockAlign, data.Length)];
            data = data[block.Length..];

            for (int channel = 0; channel < channels; channel++)
            {
                int predictor = block[channel] * 4;
                if (predictor + 4 > coefficients.Length)
                {
                    return null;
                }

                coefficient1[channel] = BinaryPrimitives.ReadInt16LittleEndian(coefficients[predictor..]);
                coefficient2[channel] = BinaryPrimitives.ReadInt16LittleEndian(coefficients[(predictor + 2)..]);
                step[channel] = Word(block, 0, channel);
                newer[channel] = Word(block, 1, channel);
                older[channel] = Word(block, 2, channel);
                samples[at + channel] = (short)older[channel];
                samples[at + channels + channel] = (short)newer[channel];
            }

            at += channels * 2;
            int count = (FramesOf(block.Length) - 2) * channels;

            for (int index = 0; index < count; index++)
            {
                int channel = index % channels;
                byte pair = block[header + (index / 2)];
                int four = index % 2 == 0 ? pair >> 4 : pair & 0xF;
                int predicted = ((newer[channel] * coefficient1[channel]) + (older[channel] * coefficient2[channel])) >> 8;
                int sample = Math.Clamp(predicted + (step[channel] * (four < 8 ? four : four - 16)), short.MinValue, short.MaxValue);

                step[channel] = Math.Max(16, (step[channel] * StepScale[four]) >> 8);
                (older[channel], newer[channel]) = (newer[channel], sample);
                samples[at++] = (short)sample;
            }
        }

        return samples;

        int FramesOf(int bytes) => blockFrames - ((blockAlign - bytes) * 2 / channels);

        int Word(ReadOnlySpan<byte> block, int word, int channel) =>
            BinaryPrimitives.ReadInt16LittleEndian(block[(channels + (((word * channels) + channel) * 2))..]);
    }
}
