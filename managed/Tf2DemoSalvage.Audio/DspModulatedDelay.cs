using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>`MDY`: a delay line whose length wanders, a new one picked every so many samples and slid to (B1020; <c>DspStagesConformanceTests</c>).</summary>
/// <param name="line">The line, at its longest.</param>
/// <param name="period">The samples between picks; 0 for never.</param>
/// <param name="depth">How far down a pick goes, of the line's length.</param>
/// <param name="glide">The seconds a slide takes.</param>
/// <param name="mix">How much of the line is heard, in 4,096ths; the rest is the input.</param>
/// <param name="random">Where picks come from.</param>
internal sealed class DspModulatedDelay(DspDelay line, int period, float depth, float glide, int mix, UniformRandomStream random) : IDspProcessor
{
    private readonly DspRamp _slide = new();
    private int _delay = line.Length;
    private int _next;
    private int _slid;
    private bool _sliding;

    /// <summary>The samples since the last pick.</summary>
    private int _count;

    /// <inheritdoc/>
    public int Next(int sample)
    {
        int delayed = line.Tap(_delay);
        int output;

        if (_sliding)
        {
            output = line.Next(sample, delayed + (((line.Tap(_next) - delayed) * _slid) >> 12));
            _slid = _slide.Next();

            if (_slide.Done)
            {
                _delay = _next;
                _sliding = false;
            }
        }
        else
        {
            output = line.Next(sample, delayed);
        }

        if (period != 0 && _count++ == period)
        {
            _count = 0;
            _next = Math.Min(random.RandomInt(DspMath.Trunc((float)((1.0 - depth) * line.Length)), line.Length), line.Length);
            _slide.Start(glide, 0, DspMath.One);
            _slid = 0;
            _sliding = true;
        }

        return mix switch
        {
            DspMath.One => output,
            DspMath.One / 2 => (output + sample) >> 1,
            _ => sample + (((output - sample) * mix) >> 12),
        };
    }
}
