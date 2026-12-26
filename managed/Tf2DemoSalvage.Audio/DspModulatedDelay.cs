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
            SlideTo(random.RandomInt(DspMath.Trunc((float)((1.0 - depth) * line.Length)), line.Length));
        }

        return mix switch
        {
            DspMath.One => output,
            DspMath.One / 2 => (output + sample) >> 1,
            _ => sample + (((output - sample) * mix) >> 12),
        };
    }

    /// <summary>Slides to a length of its own choosing (<c>I:0x18003c800</c>).</summary>
    /// <param name="by">-1 for the whole length, 1 for none of it.</param>
    /// <remarks>*Not built:* below -2, which turns the output over; nothing in the engine asks for it.</remarks>
    public void Turn(float by) => SlideTo(DspMath.Trunc((float)(-(by + 1.0) * 0.5) * line.Length) + line.Length);

    /// <summary>Slides to so much less than its whole length, for a wave that sweeps it (<c>I:0x1800342f0</c>).</summary>
    /// <param name="by">In 16,384ths of its length.</param>
    public void SlideDown(int by) => SlideTo(line.Length - ((by * line.Length) >> 14));

    /// <summary>Slides to a length, its own at most (<c>I:0x18003c210</c>) and, where the engine reads past its line, none at least.</summary>
    private void SlideTo(int length)
    {
        _next = Math.Clamp(length, 0, line.Length);
        _slide.Start(glide, 0, DspMath.One);
        _slid = 0;
        _sliding = true;
    }
}
