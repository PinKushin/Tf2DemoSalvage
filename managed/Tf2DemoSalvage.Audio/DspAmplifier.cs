using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>`AMP`: a gain that may clip its input and may move by itself (B1020; <c>DspStagesConformanceTests</c>).</summary>
/// <remarks>
/// **Water's fades once and stays**: a ramp rests one step short of its target, so the gain is never the low one it is compared with,
/// and the alternation picks the low one again. That is the engine's arithmetic, kept.
/// </remarks>
internal sealed class DspAmplifier : IDspProcessor
{
    private readonly UniformRandomStream _random;
    private readonly int _threshold;
    private readonly int _mix;
    private readonly int _most;
    private readonly int _least;
    private readonly int _period;
    private readonly float _glide;
    private readonly bool _picks;
    private int _gain;
    private int _count;
    private DspRamp? _ramp;

    /// <summary>One at its full gain.</summary>
    /// <param name="parameters">Gain, threshold, distortion's share, distortion's feedback (which nothing reads), rate, depth, glide in ms, random.</param>
    /// <param name="random">Where a random gain comes from.</param>
    public DspAmplifier(ReadOnlySpan<float> parameters, UniformRandomStream random)
    {
        _random = random;
        _gain = _most = DspMath.Trunc(parameters[0] * DspMath.One);
        _threshold = DspMath.Trunc(parameters[1] * 32767f);
        _mix = DspMath.Trunc(parameters[2] * DspMath.One);

        if (parameters[4] > 0f)
        {
            _period = DspMath.Trunc((float)(1.0 / Math.Max(0.01f, parameters[4])) * SoundPaint.OutputRate);
            _glide = parameters[6] / 1000f;
        }

        _least = _most - ((_most * DspMath.Trunc(parameters[5] * DspMath.One)) >> 12);
        _picks = parameters[7] > 0f;
        _count = _period;
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        if (_threshold < 4096 && _mix != 0)
        {
            int clipped = sample > _threshold ? _threshold : Math.Max(sample, -_threshold);
            sample = _mix >= DspMath.One ? clipped : sample + (((clipped - sample) * _mix) >> 12);
        }

        int output = (_gain * sample) >> 12;

        if (_ramp is { } ramp)
        {
            _gain = ramp.Next();
            _ramp = ramp.Done ? null : ramp;
        }

        if (_period != 0 && _count-- == 0)
        {
            _count = _period;
            int other = _gain == _least ? _most : _least;
            _ramp = new DspRamp(_glide, _gain, _picks ? _random.RandomInt(_least, _most) : other);
        }

        return output;
    }
}
