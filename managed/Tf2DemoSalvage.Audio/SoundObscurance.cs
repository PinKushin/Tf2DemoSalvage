using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Audio;

/// <summary>A line through the world alone, `CTraceFilterWorldOnly`: brushes and terrain, no prop, door or player.</summary>
/// <param name="from">Where it starts.</param>
/// <param name="to">Where it would end.</param>
/// <returns>`trace.fraction` and `trace.startsolid`.</returns>
public delegate (float Fraction, bool StartSolid) WallTrace((float X, float Y, float Z) from, (float X, float Y, float Z) to);

/// <summary>What the walls do to one channel: `ob_gain`, `ob_gain_target` and which cycle it was traced in (<see cref="SoundObscurance"/>).</summary>
/// <param name="Gain">`ob_gain` (<c>+0x11c</c>), what its gain is multiplied by.</param>
/// <param name="Target">`ob_gain_target` (<c>+0x120</c>), what that moves to.</param>
/// <param name="Cycle">The cycle its traced bit was set in; the bit is clear in every other.</param>
public readonly record struct WallGain(float Gain, float Target, int Cycle);

/// <summary>What is asked of the walls for one channel.</summary>
/// <param name="Source">Where it is.</param>
/// <param name="Listener">Where the ears are.</param>
/// <param name="SoundLevel">Its <c>SNDLVL</c>.</param>
/// <param name="Radius">Its entity's model radius, 0 for none.</param>
public readonly record struct WallQuestion(
    (float X, float Y, float Z) Source, (float X, float Y, float Z) Listener, int SoundLevel, float Radius);

/// <summary>
/// How much the walls between a sound and the listener turn it down (B1039): `SND_Spatialize`'s second gain, engine.dll of
/// 2026-12-23 (x64) <c>0x180028470</c>, eased by <c>0x180028170</c>.
/// </summary>
/// <remarks>
/// <code>
/// blocked        a line to the source stops short of 0.99 of the way; mask 0x4003, SOLID | WINDOW | MOVEABLE
/// its edges      four more lines, to the source moved up and right, up and left, by half its size and by its whole size
/// gain           snd_obscured_gain_dB for each blocked edge after the first; an edge inside a wall is not one
/// size           the model's radius, or 24 + (level - 60) * 216 / 80 without one
/// when           once as it starts; again only for a loop or a streamed ('*') sound, two of them a frame, each once a cycle;
///                a cycle ends with a frame that traced none
/// easing         a quarter-second e-fold toward the last answer; within 0.01 it is there
/// never          the view entity's own, one with no distance or an omni one, one in compatibility mode
/// </code>
/// The engine's lines start at `MainViewOrigin` and its edges face `listener_origin`: one place here, the camera's.
/// </remarks>
public sealed class SoundObscurance
{
    /// <summary>`CONTENTS_SOLID | CONTENTS_WINDOW | CONTENTS_MOVEABLE` (`bspflags.h`).</summary>
    public const int Mask = 0x4003;

    /// <summary>How many playing channels are asked again a frame (<c>0x18002856b</c>).</summary>
    private const int MostAFrame = 2;

    /// <summary>`snd_obscured_gain_dB`.</summary>
    private static float ObscuredDecibels => EngineConVars.ByName("snd_obscured_gain_dB").Number;

    private int _asked;
    private int _cycle = 1;
    private float _frameSeconds;

    /// <summary>The level's trace, or null before one is read, when nothing is behind anything.</summary>
    public WallTrace? Trace { get; set; }

    /// <summary>Whether a channel is turned down by walls at all (<c>0x1800284b7</c>, and the branch at <c>0x18002a62e</c> past it).</summary>
    /// <param name="soundLevel">Its <c>SNDLVL</c> as sent.</param>
    /// <param name="mono">Its starting mono weight: 1 with no distance, and for an omni sound (<see cref="SpeakerPan.Mono"/>).</param>
    /// <param name="local">Whether it is the view entity's own.</param>
    /// <returns>False for one that plays the same behind a wall.</returns>
    public static bool Applies(int soundLevel, float mono, bool local) => !local && mono < 1f && !SoundGain.IsCompatible(soundLevel);

    /// <summary>
    /// Whether a playing channel is asked again: a wave that loops, a streamed one (<c>'*'</c>) or a sentence (<c>'!'</c>), which
    /// <c>0x180028502</c> lets past.
    /// </summary>
    /// <param name="name">The wave as played, sound characters included.</param>
    /// <param name="loops">Whether it loops.</param>
    /// <returns>False for a one-shot, whose first answer stands.</returns>
    public static bool AsksAgain(string name, bool loops) =>
        loops || SoundGain.HasCharacter(name, '*') || SoundGain.HasCharacter(name, '!');

    /// <summary>A frame's channels are about to be asked (`S_Update`); the last frame's end is settled here.</summary>
    /// <param name="frameSeconds">
    /// The sound frame's length, which `SetSoundFrametime` (<c>0x180018f40</c>) sets and <c>0x180018fa0</c> answers: real time, a paused
    /// demo's too, or a movie's own while one records.
    /// </param>
    public void BeginFrame(float frameSeconds)
    {
        // `if ( g_snd_trace_count == 0 )` every channel's traced bit is cleared (0x180031654).
        if (_asked == 0)
        {
            _cycle++;
        }

        _asked = 0;
        _frameSeconds = Math.Max(0f, frameSeconds);
    }

    /// <summary>A channel's first pass, which asks at once, outside the frame's two.</summary>
    /// <param name="applies">Whether walls turn it down (<see cref="Applies"/>).</param>
    /// <param name="partway">Whether it starts partway in, a delay below 0.</param>
    /// <param name="question">The channel.</param>
    /// <returns>Its state.</returns>
    /// <remarks>
    /// `snd_defer_trace` is 1: a start is weighed as if nothing were between (<c>0x18002aa90</c>), so whether it is worth a
    /// channel does not ask this, and the pass that ends its frame, before anything is mixed, does.
    ///
    /// **One walls do not turn down is left with the 0 its start wrote** (<c>0x18002aae7</c>). Heard later from outside the
    /// player whose own it was, a one-shot is silent and a loop comes up from nothing.
    /// </remarks>
    public WallGain First(bool applies, bool partway, WallQuestion question)
    {
        if (partway)
        {
            return StartedPartway;
        }

        if (!applies)
        {
            return default;
        }

        float target = Target(question);
        return new WallGain(target, target, _cycle);
    }

    /// <summary>The state of a channel started partway in, whose gains the start sets to 1 (<c>0x18002f7b4</c>).</summary>
    internal static WallGain StartedPartway => new(1f, 1f, 0);

    /// <summary>A playing channel's pass.</summary>
    /// <param name="was">Its state.</param>
    /// <param name="again">Whether it is asked again: a loop or a streamed sound.</param>
    /// <param name="question">The channel.</param>
    /// <returns>Its state now.</returns>
    public WallGain Step(WallGain was, bool again, WallQuestion question)
    {
        float target = was.Target;
        int cycle = was.Cycle;

        if (again && _asked < MostAFrame && cycle != _cycle)
        {
            _asked++;
            cycle = _cycle;
            target = Target(question);
        }

        if (Math.Abs((double)(target - was.Gain)) < 0.01)
        {
            return new WallGain(target, target, cycle);
        }

        float step = Math.Abs((float)((target - was.Gain) * (_frameSeconds * 4.0)));
        return new WallGain(SpeechDucker.Approach(target, was.Gain, step), target, cycle);
    }

    /// <summary>What the lines say now.</summary>
    private float Target(WallQuestion question)
    {
        if (Trace is not { } trace || Reached(trace(question.Listener, question.Source)))
        {
            return 1f;
        }

        Vector3 source = new(question.Source.X, question.Source.Y, question.Source.Z);
        Vector3 listener = new(question.Listener.X, question.Listener.Y, question.Listener.Z);
        float size = question.Radius > 0f ? question.Radius : ((SoundGain.EncodedLevel(question.SoundLevel) - 60f) * 216f / 80f) + 24f;

        (Vector3 right, Vector3 up) = Sides(Unit(listener - source));
        Vector3 one = Unit(up + right);

        // A source more than 120 over the listener looks down for its other edges; the first are already taken (0x1800288b0).
        if (source.Z > listener.Z + 120f)
        {
            up.Z = -up.Z;
        }

        Vector3 other = Unit(up - right);
        float gain = 1f;
        int blocked = 0;

        foreach (Vector3 edge in (ReadOnlySpan<Vector3>)[one * (size * 0.5f), other * (size * 0.5f), one * size, other * size])
        {
            Vector3 at = source + edge;
            (float fraction, bool startSolid) = trace(question.Listener, (at.X, at.Y, at.Z));

            if (!Reached((fraction, startSolid)) && !startSolid && ++blocked > 1)
            {
                gain *= MathF.Pow(10f, (float)(ObscuredDecibels / 20.0));
            }
        }

        return gain;
    }

    private static bool Reached((float Fraction, bool StartSolid) trace) => trace.Fraction >= 0.99;

    /// <summary>`VectorNormalizeFast`: one with no length stays so, as a sound at the ears has, where a true division makes it no number.</summary>
    private static Vector3 Unit(Vector3 vector) => vector * (1f / MathF.Sqrt(vector.LengthSquared() + 1e-10f));

    /// <summary>`VectorVectors` (`mathlib_base.cpp`).</summary>
    private static (Vector3 Right, Vector3 Up) Sides(Vector3 forward)
    {
        if (forward.X == 0f && forward.Y == 0f)
        {
            return (new Vector3(0f, -1f, 0f), new Vector3(-forward.Z, 0f, 0f));
        }

        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        return (right, Vector3.Normalize(Vector3.Cross(right, forward)));
    }
}
