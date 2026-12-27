using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>`DFR`: all-pass lines in a row, which smear a sound (B1020; <c>DspStagesConformanceTests</c>).</summary>
internal sealed class DspDiffusor : IDspProcessor
{
    /// <summary>Each line's milliseconds at full size (<c>I:0x180034950</c>).</summary>
    private static readonly int[] Milliseconds = [13, 19, 26, 21, 32, 36, 38, 16];

    private readonly DspDelay[] _lines;

    /// <summary>A silent one.</summary>
    /// <param name="size">What the lengths are scaled by.</param>
    /// <param name="count">The lines.</param>
    /// <param name="feedback">Of each.</param>
    /// <param name="gain">Of each; 0 counts as 1.</param>
    public DspDiffusor(float size, float count, float feedback, float gain)
    {
        _lines = new DspDelay[Math.Clamp(DspMath.Trunc(count), 1, Milliseconds.Length)];
        int fed = DspMath.Trunc(Math.Min(feedback * DspMath.One, DspMath.MostFeedback));

        for (int index = 0; index < _lines.Length; index++)
        {
            int samples = DspMath.Trunc(size * Milliseconds[index]) * SoundPaint.OutputRate / 1000;
            _lines[index] = new DspDelay(DspDelayKind.AllPass, samples, fed, DspMath.Trunc((gain == 0f ? 1f : gain) * DspMath.One));
        }
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        foreach (DspDelay line in _lines)
        {
            sample = line.Next(sample);
        }

        return sample;
    }
}
