using System;

namespace Tf2DemoSalvage.Audio;

/// <summary>`FLT`: one to four filters of one pole and one zero, in a row (B1020; <c>DspPartsConformanceTests</c>).</summary>
internal sealed class DspFilter : IDspProcessor
{
    /// <summary>Half of 2 pi over the rate, with the engine's own 2 pi.</summary>
    private const double HalfTurn = 6.283185307 / SoundPaint.OutputRate * 0.5;

    private const int HighPass = 1;

    private readonly DspFilterSection[] _sections;

    private DspFilter(DspFilterSection[] sections) => _sections = sections;

    /// <summary>The first filter alone, which is all a delay line keeps of a design.</summary>
    public DspFilterSection First => _sections[0];

    /// <summary>Designs one.</summary>
    /// <param name="type">1 for a high pass, else a low pass; not asked with a width.</param>
    /// <param name="cutoff">In Hz.</param>
    /// <param name="width">Above 0 it is a band from the cutoff up.</param>
    /// <param name="quality">0 to 3, one less than the filters in the row.</param>
    /// <param name="gain">Of the first filter; the others have 1.</param>
    /// <returns>The filter, silent.</returns>
    public static DspFilter Design(float type, float cutoff, float width, float quality, float gain)
    {
        int count = Math.Clamp(DspMath.Trunc(quality), 0, 3) + 1;

        if (width > 0f)
        {
            count = Math.Max(count, 2);
        }

        DspFilterSection[] sections = new DspFilterSection[count];

        for (int index = 0; index < count; index++)
        {
            // A band is high, low, low, high.
            bool high = width > 0f ? index is 0 or 3 : DspMath.Trunc(type) == HighPass;
            sections[index] = new DspFilterSection(high, width > 0f && !high ? cutoff + width : cutoff, index == 0 ? gain : 1f);
        }

        return new DspFilter(sections);
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        foreach (DspFilterSection section in _sections)
        {
            sample = section.Next(sample);
        }

        return sample;
    }

    /// <summary>One filter of the row.</summary>
    /// <param name="high">Whether it is a high pass.</param>
    /// <param name="cutoff">In Hz.</param>
    /// <param name="gain">What its zero's two weights are scaled by.</param>
    internal sealed class DspFilterSection(bool high, float cutoff, float gain) : IDspProcessor
    {
        private readonly int _a1 = DspMath.Trunc(-Pole(cutoff) * DspMath.One);
        private readonly int _b0 = Scaled(Weight(high, cutoff), gain);
        private readonly int _b1 = Scaled(high ? -Weight(high, cutoff) : Weight(high, cutoff), gain);
        private int _was;

        /// <inheritdoc/>
        public int Next(int sample)
        {
            int v = sample - ((_a1 * _was) >> 12);
            int output = ((_b0 * v) + (_b1 * _was)) >> 12;
            _was = v;
            return output;
        }

        private static double Pole(float cutoff)
        {
            double t = Math.Tan(cutoff * HalfTurn);
            return (1.0 - t) / (1.0 + t);
        }

        private static int Weight(bool high, float cutoff) =>
            DspMath.Trunc((high ? 1.0 + Pole(cutoff) : 1.0 - Pole(cutoff)) * 0.5 * DspMath.One);

        private static int Scaled(int weight, float gain) => DspMath.Trunc(weight * gain);
    }
}
