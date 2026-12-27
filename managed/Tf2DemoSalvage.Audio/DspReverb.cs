using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>`RVA`: up to twelve delay lines side by side, summed (B1020; <c>DspStagesConformanceTests</c>).</summary>
internal sealed class DspReverb : IDspProcessor
{
    private const int MostLines = 12;

    private readonly IDspProcessor[] _lines;

    /// <summary>With the filters not in the lines, the sum's two.</summary>
    private readonly DspFilter[] _output;

    /// <summary>A silent one.</summary>
    /// <param name="parameters">
    /// Longest and shortest in ms, lines, feedback, gain, cutoff, whether the lines filter, modulation in ms and its rate, the room's
    /// width, depth and height in ms, a feedback for each, and how far apart three more taps of each line are.
    /// </param>
    /// <param name="random">What moves modulated lines.</param>
    public DspReverb(ReadOnlySpan<float> parameters, UniformRandomStream random)
    {
        bool room = DspMath.Trunc(Math.Abs(parameters[9])) != 0
            || DspMath.Trunc(Math.Abs(parameters[10])) != 0
            || DspMath.Trunc(Math.Abs(parameters[11])) != 0;
        (int Samples, int Feedback)[] lengths = room
            ? OfRoom(parameters)
            : Spread(parameters[0], parameters[1], Lines(parameters[2]), parameters[3]);

        int gain = DspMath.Trunc(parameters[4] * DspMath.One / lengths.Length);
        float cutoff = parameters[5];
        bool filtered = cutoff != 0f && DspMath.Trunc(parameters[6]) != 0;

        _output = cutoff != 0f && !filtered ? [DspFilter.Design(0f, cutoff, 0f, 0f, 1f), DspFilter.Design(0f, cutoff, 0f, 0f, 1f)] : [];
        _lines = new IDspProcessor[lengths.Length];

        for (int index = 0; index < lengths.Length; index++)
        {
            (int samples, int feedback) = lengths[index];
            float apart = parameters[15];
            DspDelayKind kind = (filtered, feedback < 0) switch
            {
                (false, _) => apart > 0f ? DspDelayKind.PlainFourTap : DspDelayKind.Plain,
                (true, true) => DspDelayKind.FilteredLinear,
                (true, false) => apart > 0f ? DspDelayKind.LowPassFourTap : DspDelayKind.LowPass,
            };
            int[] taps =
            [
                Earlier(samples, 0.96325f * apart, 441f), Earlier(samples, 1.697043f * apart, 308f), Earlier(samples, 3.141592f * apart, 220f),
            ];

            // Not Math.Abs, which throws for the least int: what a file with no shortest length makes of a feedback.
            DspDelay line = new(kind, samples, feedback < 0 ? -feedback : feedback, gain, cutoff: cutoff, taps: taps);
            _lines[index] = parameters[7] > 0f ? Modulated(line, parameters[7], parameters[8], random) : line;
        }
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        int sum = 0;

        foreach (IDspProcessor line in _lines)
        {
            sum += line.Next(sample);
        }

        foreach (DspFilter filter in _output)
        {
            sum = filter.Next(sum);
        }

        return sum;
    }

    /// <summary>A tap so much of the line before its end, and no less than some samples from its start.</summary>
    private static int Earlier(int samples, float share, float least) => DspMath.Trunc(Math.Max(samples * (1f - share), least));

    private static int Lines(float count) => DspMath.Trunc(Math.Clamp(count, 1f, MostLines));

    private static int Fed(float feedback) => DspMath.Trunc(Math.Min(feedback * DspMath.One, DspMath.MostFeedback));

    private static DspModulatedDelay Modulated(DspDelay line, float milliseconds, float rate, UniformRandomStream random)
    {
        float seconds = (float)line.Length / SoundPaint.OutputRate;

        return new DspModulatedDelay(
            line,
            DspMath.Trunc(seconds * rate * SoundPaint.OutputRate),
            Math.Clamp(milliseconds * 0.001f / seconds, 0.01f, 0.99f),
            Math.Min(seconds * rate * 0.5f, 0.02f),
            DspMath.One,
            random);
    }

    /// <summary>Lengths evenly from the shortest up, the longest never reached, each fading in the same time (<c>I:0x18003f3a0</c>).</summary>
    private static (int Samples, int Feedback)[] Spread(float longest, float shortest, int count, float feedback)
    {
        (int Samples, int Feedback)[] lines = new (int, int)[count];
        float step = (longest - shortest) / count;

        for (int index = 0; index < count; index++)
        {
            int samples = DspMath.Samples(DspMath.Trunc(index * step) + shortest);
            float fed = index == 0 ? feedback : MathF.Pow(feedback, (float)samples / lines[0].Samples);
            lines[index] = (samples, Fed(fed));
        }

        return lines;
    }

    /// <summary>
    /// Three lines a set, one for each side of the room, longest first; a feedback below 0 makes the first set's a delay before the
    /// echo (<c>I:0x18003e570</c>).
    /// </summary>
    private static (int Samples, int Feedback)[] OfRoom(ReadOnlySpan<float> parameters)
    {
        int count = ((Lines(parameters[2]) + 2) / 3) * 3;
        Span<float> size = [Math.Abs(parameters[9]), Math.Abs(parameters[10]), Math.Abs(parameters[11])];
        Span<float> fed = [parameters[12], parameters[13], parameters[14]];

        Order(size, fed, 1);
        Order(size, fed, 0);
        Order(size, fed, 1);

        if (fed[0] == 0f && fed[1] == 0f && fed[2] == 0f)
        {
            float feedback = parameters[3];
            fed[0] = MathF.Pow(feedback, (float)DspMath.Trunc(size[0]) / DspMath.Trunc(size[2]));
            fed[1] = MathF.Pow(feedback, (float)DspMath.Trunc(size[1]) / DspMath.Trunc(size[2]));
            fed[2] = feedback;
        }

        // Sides too near each other are moved apart; the longest by what the middle one was moved, the engine's own slip.
        float apart = 7 * (count / 3);
        float more = apart - (size[1] - size[2]);

        if (more >= 0f)
        {
            size[1] += more;
        }

        if (apart >= size[0] - size[1])
        {
            size[0] += more;
        }

        (int Samples, int Feedback)[] lines = new (int, int)[count];

        for (int index = 0; index < count; index++)
        {
            int set = index / 3;
            float side = size[index % 3];
            float feedback = fed[index % 3];
            int milliseconds = DspMath.Trunc(side);
            bool before = feedback < 0f && set == 0;

            if (feedback < 0f && !before)
            {
                milliseconds = Math.Max(7, DspMath.Trunc(side * 0.25f));
            }

            float extra = set == 0 ? 0f : Math.Max(milliseconds * 0.18f * set, 7f * set);
            int back = Fed(Math.Abs(feedback));
            lines[index] = ((DspMath.Trunc(extra) + milliseconds) * SoundPaint.OutputRate / 1000, before ? -back : back);
        }

        return lines;
    }

    private static void Order(Span<float> size, Span<float> fed, int first)
    {
        if (size[first + 1] > size[first])
        {
            (size[first], size[first + 1]) = (size[first + 1], size[first]);
            (fed[first], fed[first + 1]) = (fed[first + 1], fed[first]);
        }
    }
}
