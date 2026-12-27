using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>`CRS`: a delay swept by a wave (B1020; <c>DspEffectsConformanceTests</c>).</summary>
internal sealed class DspChorus : IDspProcessor
{
    private readonly DspModulatedDelay _delay;
    private readonly DspWave _wave;
    private int _was;

    /// <summary>One at its longest.</summary>
    /// <param name="wave">The wave's number.</param>
    /// <param name="rate">Its turns a second.</param>
    /// <param name="depth">The delay's length, 1 being 100 ms.</param>
    /// <param name="mix">How much of it is heard.</param>
    /// <param name="random">What fills a random wave.</param>
    public DspChorus(float wave, float rate, float depth, float mix, UniformRandomStream random)
    {
        DspDelay line = new(DspDelayKind.Linear, DspMath.Trunc(depth * 4410f), 0, DspMath.One);
        _delay = new DspModulatedDelay(line, period: 0, depth: 0f, glide: 0.005f, DspMath.Trunc(mix * DspMath.One), random);
        _wave = new DspWave(DspMath.Trunc(wave), rate, once: false, gain: 1f, random);
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        int output = _delay.Next(sample);
        int now = _wave.Next();

        // It slides anew at each step of the wave, so a quick wave never gets there.
        if (now != _was)
        {
            _was = Math.Max(0, now);
            _delay.SlideDown(_was);
        }

        return output;
    }
}
