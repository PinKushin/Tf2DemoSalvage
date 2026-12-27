using System;
using System.Numerics;

namespace Tf2DemoSalvage.Audio;

/// <summary>
/// How far the walls are at the listener's left and right, which `dsp_enhance_stereo` delays the room by, each ear by its own
/// (B1020; <c>RoomSidesConformanceTests</c>).
/// </summary>
internal sealed class RoomSides
{
    private const int Ears = 2;

    private const int RaysAnEar = 3;

    /// <summary>What a ray counts for that meets nothing, though only one of the three goes so far.</summary>
    private const float Reach = 1200f;

    /// <summary>The farthest a wall is told from another.</summary>
    private const float Farthest = 600f;

    private readonly int[] _distance = new int[Ears * RaysAnEar];

    private readonly float[] _mean = new float[Ears];

    private int _ear;
    private int _ray;
    private double _round;

    /// <summary>One frame's one ray, and each ear's delay when the round before it is whole (<c>I:0x180028fa0</c>).</summary>
    /// <param name="ears">Where the listener is.</param>
    /// <param name="right">What is to his right.</param>
    /// <param name="hostTime">`host_time`.</param>
    /// <param name="trace">The level.</param>
    /// <param name="turn">Given an ear, 0 for the left, and what its delay is turned by (<see cref="DspSlot.Turn"/>).</param>
    public void Step(Vector3 ears, Vector3 right, double hostTime, RoomTrace trace, Action<int, float> turn)
    {
        if (_ear == 0 && _ray == 0 && Math.Abs(hostTime - _round) < 0.25)
        {
            return;
        }

        if (++_ray == RaysAnEar)
        {
            _ray = 0;
            _ear = (_ear + 1) % Ears;
        }

        _distance[(_ear * RaysAnEar) + _ray] = Distance(ears, right, _ear, _ray, trace);

        // The round's end is the next one's first ray, which is in the left's mean already.
        if (_ear != 0 || _ray != 0)
        {
            return;
        }

        for (int ear = 0; ear < Ears; ear++)
        {
            float mean = Mean(ear);
            float was = _mean[ear];
            _mean[ear] = mean;

            // Only the right ear's change turns them, both at once.
            if (ear == 1 && DspMath.Trunc(mean) != 0 && Change(was, mean) >= 0.1)
            {
                turn(0, By(_mean[0]));
                turn(1, By(mean));
            }
        }

        _round = hostTime;
    }

    /// <summary>All six rays at once and both ears turned by them, for a jump that lands somewhere. Above the engine (docs/ABOVE-VALVE.md).</summary>
    /// <param name="ears">Where the listener is.</param>
    /// <param name="right">What is to his right.</param>
    /// <param name="trace">The level.</param>
    /// <param name="turn">As for <see cref="Step"/>.</param>
    public void Settle(Vector3 ears, Vector3 right, RoomTrace trace, Action<int, float> turn)
    {
        _ear = _ray = 0;

        for (int ear = 0; ear < Ears; ear++)
        {
            for (int ray = 0; ray < RaysAnEar; ray++)
            {
                _distance[(ear * RaysAnEar) + ray] = Distance(ears, right, ear, ray, trace);
            }

            _mean[ear] = Mean(ear);
            turn(ear, By(_mean[ear]));
        }
    }

    private float Mean(int ear) => (float)((_distance[ear * RaysAnEar] + _distance[(ear * RaysAnEar) + 1] + _distance[(ear * RaysAnEar) + 2]) / 3.0);

    private static double Change(float was, float now) =>
        DspMath.Trunc(was) == 0 ? 1.0 : (float)(1.0 - (Math.Min(was, now) / Math.Max(was, now)));

    /// <summary>1 at the wall, 0 from 600 units on.</summary>
    private static float By(float mean)
    {
        float along = (float)((Math.Min(mean, Farthest) / 1200.0) - 1.0);

        return -(float)(along + along + 1.0);
    }

    /// <summary>Straight out to the side, then half as far with half of ahead, and with half of behind.</summary>
    private static int Distance(Vector3 ears, Vector3 right, int ear, int ray, RoomTrace trace)
    {
        // `right` laid flat and turned a quarter to the left; one straight up or down is taken as along y.
        Vector3 ahead = right.X == 0f && right.Y == 0f ? Vector3.UnitY : Vector3.Normalize(new Vector3(-right.Y, right.X, 0f));
        Vector3 side = ear == 0 ? -right : right;
        Vector3 along = ray switch
        {
            0 => side,
            1 => ahead * 0.5f,
            _ => ahead * -0.5f,
        };
        Vector3 end = ears + ((side + along) * 0.5f * Reach);
        RoomHit met = trace(ears, end, props: true);

        return DspMath.Trunc(met.Hit ? Vector3.Distance(ears, end) * met.Fraction : Reach);
    }
}
