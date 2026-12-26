using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio;

/// <summary>A preset playing: its stages, one into the next, with what each holds (B1020).</summary>
internal sealed class DspChain : IDspProcessor
{
    /// <summary>Each kind's lowest and highest of each number (<c>I:0x18003c940</c>); a number of 0 is left as it is.</summary>
    private static readonly Dictionary<DspStageKind, (float Low, float High)[]> Limits = new()
    {
        [DspStageKind.Delay] =
            [(0, 6), (-1, 1000), (0, 0.99f), (0, 10), (0, 2), (10, 22050), (100, 11025), (0, 3), (-1, 1000), (-1, 1000), (-1, 1000)],
        [DspStageKind.Reverb] =
        [
            (0, 1000), (0, 1000), (1, 12), (0, 1), (0, 10), (10, 22050), (0, 1), (0, 50), (0, 10),
            (-1000, 1000), (-1000, 1000), (-1000, 1000), (-1, 1), (-1, 1), (-1, 1), (0, 0.333f),
        ],
        [DspStageKind.Filter] = [(0, 2), (10, 22050), (0, 11025), (0, 3), (0, 10)],
        [DspStageKind.Chorus] = [(0, 8), (0, 1000), (0, 1), (0, 1)],
        [DspStageKind.Pitch] = [(0.1f, 4), (20, 300), (1, 200)],
        [DspStageKind.Envelope] = [(0, 1), (0, 1), (0, 1), (0, 1), (0, 20000), (0, 20000), (0, 20000), (0, 20000), (0, 1)],
        [DspStageKind.Wave] = [(0, 8), (0, 16000), (0, 1), (0, 10)],
        [DspStageKind.Follower] = [(-140, 0), (0, 20000), (0, 20000), (0, 1)],
        [DspStageKind.ModulatedDelay] =
        [
            (0, 6), (0, 1000), (0, 0.99f), (0, 1), (0, 2), (10, 22050), (100, 11025), (0, 3), (0.01f, 200), (0, 1), (0.01f, 100), (0, 1),
        ],
        [DspStageKind.Diffusor] = [(0, 1), (0, 4), (0, 1), (0, 10)],
        [DspStageKind.Amplifier] = [(0, 1000), (0, 1), (0, 1), (0, 1), (0, 200), (0, 1), (0.01f, 100), (0, 1)],
    };

    private readonly List<IDspProcessor> _stages = [];

    /// <summary>Starts a preset, silent.</summary>
    /// <param name="preset">The preset.</param>
    /// <param name="random">What moves its modulated lines.</param>
    public DspChain(DspPreset preset, UniformRandomStream random)
    {
        foreach (DspStage stage in preset.Stages)
        {
            float[] p = Limited(stage);

            switch (stage.Kind)
            {
                case DspStageKind.Delay:
                    _stages.Add(Line(p));
                    break;
                case DspStageKind.Reverb:
                    _stages.Add(new DspReverb(p, random));
                    break;
                case DspStageKind.Filter:
                    _stages.Add(DspFilter.Design(p[0], p[1], p[2], p[3], p[4]));
                    break;
                case DspStageKind.Chorus:
                    _stages.Add(new DspChorus(p[0], p[1], p[2], p[3], random));
                    break;
                case DspStageKind.Pitch:
                    _stages.Add(new DspPitch(p[0], p[1], p[2]));
                    break;
                case DspStageKind.Envelope:
                    _stages.Add(new DspEnvelope(p.AsSpan(1, 3), p.AsSpan(4, 4), p[8] > 0f));
                    break;
                case DspStageKind.Wave:
                    _stages.Add(new DspWave(DspMath.Trunc(p[0]), p[1], p[2] > 0f, p[3], random));
                    break;
                case DspStageKind.Follower:
                    _stages.Add(new DspFollower(p[0], p[1], p[2], p[3] > 0f));
                    break;
                case DspStageKind.ModulatedDelay:
                    int period = p[8] == 0f ? 0 : DspMath.Period(p[8]);
                    _stages.Add(new DspModulatedDelay(Line(p), period, p[9], p[10] / 1000f, DspMath.Trunc(p[11] * DspMath.One), random));
                    break;
                case DspStageKind.Diffusor:
                    _stages.Add(new DspDiffusor(p[0], p[1], p[2], p[3]));
                    break;
                case DspStageKind.Amplifier:
                    _stages.Add(new DspAmplifier(p, random));
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>Turns its first stage, where that is a delay that can move.</summary>
    /// <param name="by">As <see cref="DspModulatedDelay.Turn"/> has it.</param>
    public void Turn(float by)
    {
        if (_stages is [DspModulatedDelay delay, ..])
        {
            delay.Turn(by);
        }
    }

    /// <inheritdoc/>
    public int Next(int sample)
    {
        foreach (IDspProcessor stage in _stages)
        {
            sample = stage.Next(sample);
        }

        return sample;
    }

    private static DspDelay Line(float[] p) => new(
        (DspDelayKind)DspMath.Trunc(p[0]),
        DspMath.Samples(Math.Abs(p[1])),
        DspMath.Trunc(p[2] * DspMath.One),
        DspMath.Trunc(p[3] * DspMath.One),
        p[4],
        p[5],
        p[6],
        p[7],
        [DspMath.Samples(Math.Abs(p[8])), DspMath.Samples(Math.Abs(p[9])), DspMath.Samples(Math.Abs(p[10]))]);

    private static float[] Limited(DspStage stage)
    {
        float[] limited = (float[])stage.Parameters.Clone();

        if (Limits.TryGetValue(stage.Kind, out (float Low, float High)[]? limits))
        {
            for (int index = 0; index < limits.Length; index++)
            {
                if (limited[index] != 0f)
                {
                    limited[index] = Math.Clamp(limited[index], limits[index].Low, limits[index].High);
                }
            }
        }

        return limited;
    }
}
