using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CViewEffects`' screen shakes (`view_effects.cpp:215-430`), which the `Shake` user message starts (B1106).</summary>
/// <remarks>
/// *Interpolated:* the extents come from the client's global random stream, which no demo carries; here from one of their own, so a shake
/// is as strong and as long as the recorder's and not the same jolts. *Not ported:* the gamepad's rumble and the haptics.
/// </remarks>
public sealed class ScreenShakes
{
    /// <summary>`SHAKE_START`.</summary>
    public const int Start = 0;

    private const int Stop = 1, SetAmplitude = 2, SetFrequency = 3, StartRumbleOnly = 4;

    /// <summary>`MAX_SHAKES`.</summary>
    private const int Most = 32;

    private readonly List<One> _shakes = [];
    private readonly UniformRandomStream _random = new();

    /// <summary>How many there are.</summary>
    public int Count => _shakes.Count;

    /// <summary>`m_vecShakeAppliedOffset`.</summary>
    public Vector3 Offset { get; private set; }

    /// <summary>`m_flShakeAppliedAngle`.</summary>
    public float Angle { get; private set; }

    /// <summary>`Shake` (`:395-431`).</summary>
    /// <param name="command">Which of the five; anything else does nothing.</param>
    /// <param name="amplitude">How far, in units.</param>
    /// <param name="frequency">How often, a second.</param>
    /// <param name="duration">How long, in seconds.</param>
    /// <param name="curtime">`gpGlobals->curtime` as the message is read.</param>
    public void Shake(int command, float amplitude, float frequency, float duration, float curtime)
    {
        switch (command)
        {
            case Start or StartRumbleOnly when _shakes.Count < Most:
                _shakes.Add(new One(amplitude, frequency, duration, curtime + duration, command == StartRumbleOnly));
                break;
            case Stop:
                _shakes.Clear();
                break;
            case SetAmplitude when Longest() is { } longest:
                longest.Amplitude = amplitude;
                break;
            case SetFrequency when Longest() is { } longest:
                longest.Frequency = frequency;
                break;
            default:
                break;
        }
    }

    /// <summary>`CalcShake` (`:229-323`): what they add this frame, those that are over retired.</summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    public void Calc(float curtime, float frameTime)
    {
        Offset = Vector3.Zero;
        Angle = 0f;

        for (int index = _shakes.Count - 1; index >= 0; index--)
        {
            One shake = _shakes[index];
            if (shake.EndTime is 0f)
            {
                // "Shouldn't be any such shakes in the list" (`:235-240`): passed over, and kept.
                continue;
            }

            if (curtime > shake.EndTime || shake.Duration <= 0f || shake.Amplitude <= 0f || shake.Frequency <= 0f)
            {
                // `FastRemove`: the last takes its place.
                _shakes[index] = _shakes[^1];
                _shakes.RemoveAt(_shakes.Count - 1);
                continue;
            }

            if (curtime > shake.NextShake)
            {
                float most = shake.Amplitude;
                shake.NextShake = curtime + (1f / shake.Frequency);
                shake.Extent = new Vector3(_random.RandomFloat(-most, most), _random.RandomFloat(-most, most), _random.RandomFloat(-most, most));
                shake.Roll =_random.RandomFloat(-most * 0.25f, most * 0.25f);
            }

            float left = (shake.EndTime - curtime) / shake.Duration;
            float quickened = left is 0f ? 0f : shake.Frequency / left;
            float share = left * left * MathF.Sin(MathF.Min(curtime * quickened, 1e8f));
            if (!shake.RumbleOnly)
            {
                Offset += shake.Extent * share;
                Angle += shake.Roll * share;
            }

            shake.Amplitude -= shake.Amplitude * (frameTime / (shake.Duration * shake.Frequency));
        }
    }

    /// <summary>`FindLongestShake` (`:370-385`).</summary>
    private One? Longest()
    {
        One? longest = null;
        foreach (One shake in _shakes)
        {
            longest = longest is null || shake.Duration > longest.Duration ? shake : longest;
        }

        return longest;
    }

    /// <summary>`screenshake_t`.</summary>
    private sealed class One(float amplitude, float frequency, float duration, float endTime, bool rumbleOnly)
    {
        public float Amplitude { get; set; } = amplitude;

        public float Frequency { get; set; } = frequency;

        public float Duration { get; } = duration;

        public float EndTime { get; } = endTime;

        public bool RumbleOnly { get; } = rumbleOnly;

        public float NextShake { get; set; }

        /// <summary>`offset` and `angle`.</summary>
        public Vector3 Extent { get; set; }

        public float Roll { get; set; }
    }
}
