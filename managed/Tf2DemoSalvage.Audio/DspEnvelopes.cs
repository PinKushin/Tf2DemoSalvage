using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>`ENV`: a gain that goes to three levels and back to nothing, once (B1020; <c>DspEffectsConformanceTests</c>).</summary>
internal sealed class DspEnvelope : IDspProcessor
{
    /// <summary>One, in its own fixed point.</summary>
    private const float Full = 16384f;

    private readonly DspRamp[] _ramps;
    private readonly bool _squared;
    private int _stage;

    /// <summary>One at its start.</summary>
    /// <param name="levels">The three levels.</param>
    /// <param name="milliseconds">How long it takes to each, and to nothing after.</param>
    /// <param name="squared">Whether the gain is taken twice.</param>
    public DspEnvelope(ReadOnlySpan<float> levels, ReadOnlySpan<float> milliseconds, bool squared)
    {
        _squared = squared;
        _ramps = new DspRamp[4];
        int from = 0;

        for (int stage = 0; stage < _ramps.Length; stage++)
        {
            int to = stage < 3 ? DspMath.Trunc(levels[stage] * Full) : 0;
            _ramps[stage] = new DspRamp(milliseconds[stage] / 1000f, from, to) { OneAtATime = true };
            from = to;
        }
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        if (_stage == _ramps.Length)
        {
            return 0;
        }

        DspRamp ramp = _ramps[_stage];
        int gain = ramp.Next();
        _stage += ramp.Done ? 1 : 0;
        int output = (gain * sample) >> 14;

        return _squared ? (output * gain) >> 14 : output;
    }
}

/// <summary>`EFO`: a gate, open while what goes in is loud (B1020; <c>DspEffectsConformanceTests</c>).</summary>
/// <remarks>With a threshold of 0 it is no gate, and gives how loud its input has been.</remarks>
internal sealed class DspFollower : IDspProcessor
{
    private readonly bool _gates;
    private readonly bool _squared;
    private readonly int _opens;
    private readonly int _shuts;
    private readonly float _attack;
    private readonly float _decay;

    /// <summary>Toward one, and over until it opens.</summary>
    private readonly DspRamp _up = new();

    private readonly DspRamp _down = new();
    private int _level;
    private bool _open;

    /// <summary>A shut one.</summary>
    /// <param name="decibels">How loud its input must be to open it, 0 or below; it shuts 1,000 under that.</param>
    /// <param name="attack">How long it takes to open, in ms.</param>
    /// <param name="decay">How long to shut.</param>
    /// <param name="squared">Whether it shuts by the square.</param>
    public DspFollower(float decibels, float attack, float decay, bool squared)
    {
        float threshold = decibels == 0f ? 0f : MathF.Pow(10f, decibels / 20f) * 32768f;

        _gates = threshold > 0f;
        _squared = squared;
        _opens = DspMath.Trunc(threshold);
        _shuts = DspMath.Trunc(Math.Max(1f, threshold - 1000f));
        _attack = attack / 1000f;
        _decay = decay / 1000f;
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        int loud = Math.Abs(sample);
        _level = (((_level - loud) * 2047) >> 11) + loud;

        if (!_gates)
        {
            return _level;
        }

        bool was = _open;
        _open = _level >= (was ? _shuts : _opens);

        if (_open != was)
        {
            // From where the other had got to, and the other is over.
            (DspRamp left, DspRamp next, int rest, float time) = _open ? (_down, _up, 0, _attack) : (_up, _down, DspMath.One, _decay);
            int from = left.Done ? rest : left.Next();
            left.End();
            next.Start(time, from, DspMath.One - rest);

            return Gated(sample, from);
        }

        if (_open)
        {
            return _up.Done ? sample : Gated(sample, _up.Next());
        }

        return _down.Done ? 0 : Gated(sample, _down.Next());
    }

    private int Gated(int sample, int gain)
    {
        int output = (gain * sample) >> 12;

        return _squared && !_open ? (output * gain) >> 12 : output;
    }
}
