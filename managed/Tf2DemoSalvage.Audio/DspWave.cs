using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>`LFO`: a wave of its own, whatever goes in (B1020; <c>DspEffectsConformanceTests</c>).</summary>
/// <remarks>From 0 to 16,383, one side only. The two of <c>LOG</c> go to twice that.</remarks>
internal sealed class DspWave : IDspProcessor
{
    /// <summary>The longest a wave is, in samples: its turns a second are counted in 44,100 / 512.</summary>
    private const int Samples = 512;

    private const float Top = 16383f;

    /// <summary>Two of the steps' fraction, as <see cref="DspRamp"/> has it.</summary>
    private const int FractionBits = 20;

    /// <summary>The wave and one more, which is silent: the position is let as far as 512 before it is taken back.</summary>
    private readonly int[] _wave = new int[Samples + 1];

    private readonly int _step;
    private readonly bool _once;
    private readonly int _gain;
    private int _fraction;
    private int _position;
    private bool _over;

    /// <summary>One at its start.</summary>
    /// <param name="kind">The wave, by the number the file's words give; past 8 is 8.</param>
    /// <param name="rate">Its turns a second.</param>
    /// <param name="once">Whether it stops after one.</param>
    /// <param name="gain">What it is scaled by.</param>
    /// <param name="random">What fills the random one.</param>
    public DspWave(int kind, float rate, bool once, float gain, UniformRandomStream random)
    {
        _once = once;
        _gain = DspMath.Trunc(gain * DspMath.One);
        _step = DspRamp.Step(rate / ((float)SoundPaint.OutputRate / Samples));

        for (int at = 0; at < Samples; at++)
        {
            _wave[at] = Sample(Math.Min(kind, 8), at, random);
        }
    }

    /// <inheritdoc/>
    public int Next(int sample) => Next();

    /// <summary>The next of the wave.</summary>
    /// <returns>The value.</returns>
    public int Next()
    {
        if (!_over)
        {
            _fraction += _step;
            int position = _position + (_fraction >> FractionBits);
            _fraction &= (1 << FractionBits) - 1;

            if (_once)
            {
                _over = _step == 0 || position < 0 || position >= Samples;
                _position = _over ? _position : position;
            }
            else
            {
                // Past its end it is 513 back, not 512, and before its start as far on.
                position -= position > Samples ? Samples + 1 : 0;
                _position = position + (position < 0 ? Samples + 1 : 0);
            }
        }

        int value = _wave[_position];

        return _gain == DspMath.One ? value : (value * _gain) >> 12;
    }

    /// <summary>One sample of a wave (<c>I:0x18003b5d0</c>), each in floats and cut to a whole.</summary>
    private static int Sample(int kind, int at, UniformRandomStream random)
    {
        float along = (float)at / Samples;
        int up = DspMath.Trunc(at * Top / Samples);

        return kind switch
        {
            1 => DspMath.Trunc(at > Samples / 2 ? 32766f - (at * 32766 / (float)Samples) : at * 32766 / (float)Samples),
            2 => at > Samples / 2 ? 0 : (int)Top,
            3 or 7 => up,
            4 => random.RandomInt(0, (int)Top),
            5 => DspMath.Trunc(MathF.Pow(2f, along) * Top),
            6 => DspMath.Trunc(MathF.Pow(2f, 1f - along) * Top),
            8 => (int)Top - up,
            _ => ((int)Top - DspMath.Trunc(MathF.Sin((float)((at * Math.Tau / Samples) + (Math.PI * 1.5))) * -Top)) / 2,
        };
    }
}
