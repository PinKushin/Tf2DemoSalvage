using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>The kinds of delay line, by the number <c>dsp_presets.txt</c> gives them.</summary>
/// <remarks>
/// *Not built:* 5 and 6, the four-tap lines, which no preset TF2 ships asks for; they play as <see cref="LowPass"/> and
/// <see cref="Plain"/>, the same lines without their taps.
/// </remarks>
internal enum DspDelayKind
{
    /// <summary>The input, and the line fed back.</summary>
    Plain = 0,

    /// <summary>Fed back and forward, every pitch as loud.</summary>
    AllPass = 1,

    /// <summary>As <see cref="Plain"/>, with a low pass in what is fed back.</summary>
    LowPass = 2,

    /// <summary>The delay alone.</summary>
    Linear = 3,

    /// <summary>The delay and a low pass, whose gain is the feedback asked.</summary>
    FilteredLinear = 4,

    /// <summary>`LOWPASS_4TAP`.</summary>
    LowPassFourTap = 5,

    /// <summary>`PLAIN_4TAP`.</summary>
    PlainFourTap = 6,
}

/// <summary>`DLY`: a delay line (B1020; <c>DspPartsConformanceTests</c>).</summary>
internal sealed class DspDelay : IDspProcessor
{
    private readonly DspDelayKind _kind;
    private readonly int[] _line;
    private readonly int _feedback;
    private readonly int _gain;
    private readonly DspFilter.DspFilterSection? _filter;
    private int _at;

    /// <summary>A silent line.</summary>
    /// <param name="kind">Its kind.</param>
    /// <param name="samples">Its length.</param>
    /// <param name="feedback">In 4,096ths.</param>
    /// <param name="gain">In 4,096ths; 0 counts as one.</param>
    /// <param name="filterType">The filter's type, for a kind that has one.</param>
    /// <param name="cutoff">Its cutoff.</param>
    /// <param name="width">Its width.</param>
    /// <param name="quality">Its quality, of which the line keeps the first filter only.</param>
    public DspDelay(
        DspDelayKind kind, int samples, int feedback, int gain, float filterType = 0f, float cutoff = 0f, float width = 0f, float quality = 0f)
    {
        _kind = kind switch
        {
            DspDelayKind.LowPassFourTap => DspDelayKind.LowPass,
            DspDelayKind.PlainFourTap => DspDelayKind.Plain,
            _ => kind,
        };

        Length = samples;
        _line = new int[samples + 1];
        bool linear = _kind is DspDelayKind.Linear or DspDelayKind.FilteredLinear;
        _feedback = linear ? 0 : Math.Min(feedback, DspMath.One - 1);
        _gain = linear ? DspMath.One : StoredGain(feedback, gain);

        if (_kind is DspDelayKind.LowPass or DspDelayKind.FilteredLinear)
        {
            _filter = DspFilter.Design(filterType, cutoff, width, quality, feedback * (1f / DspMath.One)).First;
        }
    }

    /// <summary>The line's length in samples, the longest delay it can give.</summary>
    public int Length { get; }

    /// <summary>What the line held some samples ago; no samples ago is one more than its length, the slot about to be written.</summary>
    /// <param name="samples">How long ago.</param>
    /// <returns>The value.</returns>
    public int Tap(int samples)
    {
        int index = _at - samples;
        return _line[index < 0 ? index + _line.Length : index];
    }

    /// <inheritdoc/>
    public int Next(int sample) => Next(sample, Tap(Length));

    /// <summary>The next sample, with what comes out of the line named by the caller: a line whose delay moves (<see cref="DspModulatedDelay"/>).</summary>
    /// <param name="sample">The input.</param>
    /// <param name="delayed">What the line gives.</param>
    /// <returns>The output.</returns>
    public int Next(int sample, int delayed)
    {
        (int stored, int output) = _kind switch
        {
            DspDelayKind.AllPass => FedForward(sample + ((delayed * _feedback) >> 12), delayed),
            DspDelayKind.LowPass => Loud(sample + _filter!.Next(delayed)),
            DspDelayKind.Linear => (sample, delayed),
            DspDelayKind.FilteredLinear => (sample, (_filter!.Next(delayed) * _gain) >> 12),
            _ => Loud(sample + ((delayed * _feedback) >> 12)),
        };

        _line[_at] = stored;
        _at = _at + 1 == _line.Length ? 0 : _at + 1;
        return output;
    }

    private (int Stored, int Output) Loud(int stored) => (stored, (stored * _gain) >> 12);

    private (int Stored, int Output) FedForward(int stored, int delayed) =>
        (stored, ((delayed + (-(stored * _feedback) >> 12)) * _gain) >> 12);

    /// <summary>A long tail is turned down: from three quarters of feedback up, to a quarter of the gain asked (<c>G:0x180034550</c>).</summary>
    private static int StoredGain(int feedback, int gain)
    {
        float fed = Math.Min(feedback * (1f / DspMath.One), 0.999f);

        // The inner division is single and the outer double (divss, then divsd, G:0x18003477f), which decides the last step.
        float level = Math.Clamp(DspMath.Trunc(4096.0 / (1f / (1f - fed))) * 4f, 1024f, 4096f);
        return DspMath.Trunc(level * (gain == 0 ? DspMath.One : gain) * (1f / DspMath.One));
    }
}
