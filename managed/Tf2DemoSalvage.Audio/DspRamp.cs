using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>One stage of the room effect: a sample in, a sample out (B1020).</summary>
internal interface IDspProcessor
{
    /// <summary>The next sample.</summary>
    /// <param name="sample">The input, an int in 16-bit range.</param>
    /// <returns>The output.</returns>
    public int Next(int sample);
}

/// <summary>The engine's number habits, which the effect's stages share.</summary>
internal static class DspMath
{
    /// <summary>One, in the effect's fixed point.</summary>
    public const int One = 4096;

    /// <summary>The most a feedback is: 0.999 of one, before it is made an int.</summary>
    public const float MostFeedback = 4091.904f;

    /// <summary><c>cvttss2si</c>: toward zero, and the least int for what no int holds.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The int.</returns>
    public static int Trunc(double value) => value > -2147483649.0 && value < 2147483648.0 ? (int)value : int.MinValue;

    /// <summary>A length of time in samples.</summary>
    /// <param name="milliseconds">The time.</param>
    /// <returns>Its samples at 44,100.</returns>
    public static int Samples(float milliseconds) => Trunc(milliseconds * SoundPaint.OutputRate / 1000f);

    /// <summary>The samples between two turns of a stage that moves by itself (<c>I:0x180033f58</c>, <c>I:0x18003c8bf</c>).</summary>
    /// <param name="rate">Turns a second, above 0.</param>
    /// <returns>The samples: the inverse is made a float first, which can cost one.</returns>
    public static int Period(float rate) => Trunc((float)(1.0 / rate) * SoundPaint.OutputRate);
}

/// <summary>`RMP`: a ramp between two ints that never gives the second (B1020; <c>DspPartsConformanceTests</c>).</summary>
/// <remarks>The call that would reach the end stays where the last left it, so a ramp rests one step short, as the engine's does.</remarks>
internal sealed class DspRamp
{
    private const int FractionBits = 20;

    private int _from;
    private int _sign;
    private int _range;
    private int _step;
    private int _fraction;
    private int _position;

    /// <summary>One that is over, at 0, for a stage to start as it needs it.</summary>
    public DspRamp() => Done = true;

    /// <summary>A ramp about to start.</summary>
    /// <param name="seconds">How long it takes.</param>
    /// <param name="from">Where it starts.</param>
    /// <param name="to">Where it heads.</param>
    public DspRamp(float seconds, int from, int to) => Start(seconds, from, to);

    /// <summary>Starts it afresh.</summary>
    /// <param name="seconds">How long it takes.</param>
    /// <param name="from">Where it starts.</param>
    /// <param name="to">Where it heads.</param>
    public void Start(float seconds, int from, int to)
    {
        Done = false;
        _fraction = _position = 0;
        _from = from;
        _sign = to < from ? -1 : 1;
        _range = Math.Abs(to - from);

        _step = Step((float)_range / DspMath.Trunc(seconds * SoundPaint.OutputRate));
        _last = from;
    }

    /// <summary>A step with 20 bits of fraction, as every counter of the effect's has it.</summary>
    /// <param name="step">The step.</param>
    /// <returns>It, or the least int for one of 2,048 or more, which ends a ramp at its start, as the engine's 32 bits do.</returns>
    public static int Step(float step)
    {
        int whole = DspMath.Trunc(step);

        return DspMath.Trunc((whole > 4095 ? 4095f + (step - whole) : step) * (1 << FractionBits));
    }

    /// <summary>Whether what it gives goes toward its value by one a call at most, however long the ramp is.</summary>
    public bool OneAtATime { get; init; }

    private int _last;

    /// <summary>Stops it where it is.</summary>
    public void End() => Done = true;

    /// <summary>Whether it is over.</summary>
    public bool Done { get; private set; }

    /// <summary>The next value.</summary>
    /// <returns>The value.</returns>
    public int Next()
    {
        if (!Done)
        {
            _fraction += _step;
            int position = _position + (_fraction >> FractionBits);
            _fraction &= (1 << FractionBits) - 1;

            if (_step == 0 || position < 0 || position >= _range)
            {
                Done = true;
            }
            else
            {
                _position = position;
            }
        }

        int value = _from + (_sign * _position);

        if (OneAtATime && value != _last)
        {
            value = _last + _sign;
        }

        _last = value;

        return value;
    }
}
