using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// How a wall turns a sound down (B1039): engine.dll of 2026-12-23 (x64), <c>0x180028470</c> and <c>0x180028170</c>.
/// </summary>
/// <remarks>
/// <code>
/// 1800284b7  not attenuated, or the view entity's own              -> 1
/// 180028502  not its first pass, no sentence, no loop, no stream   -> ease to the last answer
/// 18002856b  two asked this frame, or its traced bit set           -> ease to the last answer
/// 1800286a5  line to the source, mask 0x4003, world only; hit when it ends before 0.99
/// 180028765  size = radius > 0 ? radius : (level - 60) * 216 / 80 + 24
/// 180028864  VectorVectors( listener - source ); vecl = up + right; if source.z > listener.z + 120, up.z = -up.z; vecr = up - right
/// 180028af8  half vecl, half vecr, vecl, vecr: a line that ends early and did not start solid counts, and
///            each after the first multiplies by 10 ^ ( snd_obscured_gain_dB / 20 )
/// 1800281cd  |new - ob_gain| &lt; 0.01 -> there; else Approach( new, ob_gain, |(new - ob_gain) * frametime * 4| )
/// 180031654  a frame that asked nothing clears every channel's traced bit
/// </code>
/// </remarks>
public sealed class SoundObscuranceConformanceTests
{
    /// <summary><c>10 ^ (-2.70 / 20)</c>.</summary>
    private const float Once = 0.7328245f;

    private static readonly WallQuestion Ahead = new((0f, 0f, 0f), (-500f, 0f, 0f), SoundLevel: 75, Radius: 100f);

    /// <summary>Lines answered in the order they are asked, and where each went.</summary>
    private static SoundObscurance Answering(List<(float X, float Y, float Z)> asked, params (float Fraction, bool StartSolid)[] answers) => new()
    {
        Trace = (_, to) =>
        {
            asked.Add(to);
            return answers[(asked.Count - 1) % answers.Length];
        },
    };

    private static readonly (float, bool) Hit = (0.5f, false), Clear = (1f, false), Inside = (0.5f, true);

    [Test]
    public void First_AClearLine_IsWholeAndAsksNoEdge()
    {
        List<(float X, float Y, float Z)> asked = [];

        Answering(asked, Clear).First(applies: true, partway: false, Ahead).Gain.ShouldBe(1f);

        asked.ShouldBe([(0f, 0f, 0f)]);
    }

    /// <remarks>A line that ends within a hundredth of the source has reached it: a sound on a wall is not behind it.</remarks>
    [TestCase(0.98f, 5)]
    [TestCase(0.99f, 1)]
    public void First_ALineEndingNearTheSource_HasReachedItFrom99Hundredths(float fraction, int lines)
    {
        List<(float X, float Y, float Z)> asked = [];

        _ = Answering(asked, (fraction, false)).First(applies: true, partway: false, Ahead);

        asked.Count.ShouldBe(lines);
    }

    [Test]
    public void First_ABlockedLine_AsksHalfAndWholeSizeUpAndToEachSide()
    {
        List<(float X, float Y, float Z)> asked = [];

        _ = Answering(asked, Hit).First(applies: true, partway: false, Ahead);

        (float, float, float)[] expected = [(0f, 0f, 0f), (0f, 35.355f, 35.355f), (0f, -35.355f, 35.355f), (0f, 70.711f, 70.711f), (0f, -70.711f, 70.711f)];
        asked.Select(static to => (MathF.Round(to.X, 3), MathF.Round(to.Y, 3), MathF.Round(to.Z, 3))).ShouldBe(expected);
    }

    /// <remarks>65 dB comes back out of its channel as it went in or one less, as <see cref="SoundGain"/>'s curve has it.</remarks>
    [Test]
    public void First_ASoundWithNoRadius_IsSizedByItsLevel()
    {
        List<(float X, float Y, float Z)> asked = [];

        _ = Answering(asked, Hit).First(applies: true, partway: false, Ahead with { SoundLevel = 100, Radius = 0f });

        float size = asked[3].Z * MathF.Sqrt(2f);
        size.ShouldBe(((SoundGain.EncodedLevel(100) - 60) * 2.7f) + 24f, 0.001f);
        size.ShouldBeInRange(129.2f, 132.1f);
    }

    /// <remarks>"Up" from a source over the listener leans away from him, and only its height is turned over: its lean is kept.</remarks>
    [TestCase(120f, 1)]
    [TestCase(121f, -1)]
    public void First_ASourceMoreThan120Overhead_LooksDownForItsOtherEdgesOnly(float height, int other)
    {
        List<(float X, float Y, float Z)> asked = [];
        WallQuestion question = new((0f, 0f, height), (-500f, 0f, 0f), 75, 100f);

        _ = Answering(asked, Hit).First(applies: true, partway: false, question);

        asked.Skip(1).Select(to => MathF.Sign(to.Z - height)).ShouldBe([1, other, 1, other]);
        asked.Skip(1).Select(static to => MathF.Sign(to.Y)).ShouldBe([1, -1, 1, -1]);
        asked.Skip(1).Select(static to => MathF.Sign(to.X)).Distinct().ShouldHaveSingleItem().ShouldBe(-1);
    }

    /// <remarks>Straight over the listener `VectorVectors` has no side to take, and names one.</remarks>
    [Test]
    public void First_ASourceStraightOverhead_TakesItsSidesFromTheMapsAxes()
    {
        List<(float X, float Y, float Z)> asked = [];

        _ = Answering(asked, Hit).First(applies: true, partway: false, new WallQuestion((0f, 0f, 100f), (0f, 0f, 0f), 75, 100f));

        asked.Skip(3).Select(static to => (MathF.Round(to.X, 3), MathF.Round(to.Y, 3), to.Z)).ShouldBe([(70.711f, -70.711f, 100f), (70.711f, 70.711f, 100f)]);
    }

    /// <remarks>The engine's fast normalise leaves no direction as none; a true one would send every line to nowhere.</remarks>
    [Test]
    public void First_ASoundAtTheEarsInsideAWall_AsksEdgesThatArePlaces()
    {
        List<(float X, float Y, float Z)> asked = [];

        _ = Answering(asked, Inside).First(applies: true, partway: false, Ahead with { Listener = Ahead.Source });

        asked.Count.ShouldBe(5);
        asked.ShouldAllBe(static to => float.IsFinite(to.X) && float.IsFinite(to.Y) && float.IsFinite(to.Z));
    }

    [Test]
    public void Mask_TheLines_AreStoppedBySolidGlassAndWhatMoves() => SoundObscurance.Mask.ShouldBe(0x1 | 0x2 | 0x4000);

    private static IEnumerable<TestCaseData> Edges()
    {
        yield return new TestCaseData(new[] { Hit, Hit, Clear, Clear, Clear }, 1f).SetArgDisplayNames("one, free");
        yield return new TestCaseData(new[] { Hit, Hit, Clear, Hit, Clear }, Once).SetArgDisplayNames("two");
        yield return new TestCaseData(new[] { Hit, Hit, Hit, Hit, Clear }, Once * Once).SetArgDisplayNames("three");
        yield return new TestCaseData(new[] { Hit, Hit, Hit, Hit, Hit }, Once * Once * Once).SetArgDisplayNames("all four");
        yield return new TestCaseData(new[] { Hit, Inside, Hit, Hit, Inside }, Once).SetArgDisplayNames("one that starts inside a wall is none");
        yield return new TestCaseData(new[] { Inside, Hit, Hit, Hit, Hit }, Once * Once * Once).SetArgDisplayNames("a listener inside a wall is behind it");
    }

    [TestCaseSource(nameof(Edges))]
    public void First_BlockedEdges_EachAfterTheFirstCosts27Decibels((float, bool)[] answers, float gain) =>
        Answering([], answers).First(applies: true, partway: false, Ahead).Gain.ShouldBe(gain, 0.00001f);

    [TestCase(false, false, 0f)]
    [TestCase(true, true, 1f)]
    public void First_OneThatDoesNotAsk_HoldsWhatItsStartWrote(bool applies, bool partway, float gain)
    {
        List<(float X, float Y, float Z)> asked = [];

        WallGain first = Answering(asked, Hit).First(applies, partway, Ahead);

        (first.Gain, first.Target, asked.Count).ShouldBe((gain, gain, 0));
    }

    [TestCase(75, 0f, false, true)]
    [TestCase(75, 0f, true, false)]
    [TestCase(75, 1f, false, false)]
    [TestCase(255, 0f, false, true)]
    [TestCase(256, 0f, false, false)]
    public void Applies_TheOwnTheOmniAndCompatibilityMode_AreNotTurnedDown(int soundLevel, float mono, bool local, bool expected) =>
        SoundObscurance.Applies(soundLevel, mono, local).ShouldBe(expected);

    [Test]
    public void Step_AThirdChannelInAFrame_WaitsForTheNextAndACycleEndsWithAFrameThatAskedNone()
    {
        List<(float X, float Y, float Z)> asked = [];
        SoundObscurance walls = Answering(asked, Clear);
        WallGain[] channels = [new(1f, 1f, 0), new(1f, 1f, 0), new(1f, 1f, 0)];
        List<int> perFrame = [];

        for (int frame = 0; frame < 5; frame++)
        {
            walls.BeginFrame(0.01f);
            int before = asked.Count;

            for (int index = 0; index < channels.Length; index++)
            {
                channels[index] = walls.Step(channels[index], again: true, Ahead);
            }

            perFrame.Add(asked.Count - before);
        }

        perFrame.ShouldBe([2, 1, 0, 2, 1]);
    }

    /// <remarks>A first pass is no part of the frame's two, and is that channel's turn in the cycle.</remarks>
    [Test]
    public void First_ThreeStartsInAFrame_LeaveItsTwoAndTakeTheirOwnTurns()
    {
        List<(float X, float Y, float Z)> asked = [];
        SoundObscurance walls = Answering(asked, Clear);
        walls.BeginFrame(0.01f);
        WallGain[] started = [.. Enumerable.Range(0, 3).Select(_ => walls.First(applies: true, partway: false, Ahead))];
        asked.Clear();

        foreach (WallGain channel in started)
        {
            _ = walls.Step(channel, again: true, Ahead);
        }

        asked.ShouldBeEmpty("each has had its turn");
        _ = walls.Step(new WallGain(1f, 1f, 0), again: true, Ahead);
        _ = walls.Step(new WallGain(1f, 1f, 0), again: true, Ahead);
        asked.Count.ShouldBe(2);
    }

    [Test]
    public void Step_AOneShot_IsNotAskedAgain()
    {
        List<(float X, float Y, float Z)> asked = [];
        SoundObscurance walls = Answering(asked, Hit);
        walls.BeginFrame(0.01f);

        walls.Step(new WallGain(1f, 1f, 0), again: false, Ahead).Gain.ShouldBe(1f);

        asked.ShouldBeEmpty();
    }

    /// <remarks>A hundredth of a second is a twenty-fifth of the way, however far that is.</remarks>
    [Test]
    public void Step_AnAnswerThatMoved_IsEasedTowardByFourTimesTheFrame()
    {
        SoundObscurance walls = Answering([], Hit);
        walls.BeginFrame(0.01f);
        float target = Once * Once * Once;

        WallGain now = walls.Step(new WallGain(1f, 1f, 0), again: true, Ahead);

        now.Target.ShouldBe(target, 0.00001f);
        now.Gain.ShouldBe(1f - ((1f - target) * 0.04f), 0.00001f);

        walls.Step(now with { Gain = target + 0.0099f }, again: false, Ahead).Gain.ShouldBe(now.Target);
        walls.Step(now with { Gain = target + 0.0101f }, again: false, Ahead).Gain.ShouldBeGreaterThan(now.Target);
    }

    [TestCase(0f)]
    [TestCase(-1f)]
    public void Step_AFrameOfNoLength_MovesNothing(float seconds)
    {
        SoundObscurance walls = Answering([], Hit);
        walls.BeginFrame(seconds);

        walls.Step(new WallGain(0.5f, 1f, 0), again: false, Ahead).Gain.ShouldBe(0.5f);
    }

    [Test]
    public void GainsAt_AChannelBehindAWall_IsItsDistancesGainTimesTheWalls()
    {
        SceneSound sound = new(1, "ambient/hum.wav", 1, 3, 0, 1f, 75, 100, 0f, 0f, 0f, 0f);
        ActiveLoops loops = new();
        loops.Walls.Trace = static (_, _) => (0.5f, false);
        loops.Track(sound, 7, walls: loops.Walls.First(applies: true, partway: false, Ahead));

        float gain = loops.GainsAt(-500f, 0f, 0f, 1f).ShouldHaveSingleItem().Gain;

        gain.ShouldBe(SoundGain.AtDistance(75, 500f) * Once * Once * Once, 0.00001f);
    }

    /// <remarks>His own is heard ahead of him whatever is there; once the view leaves him its one-shot holds the 0 its start wrote.</remarks>
    [Test]
    public void Obscure_TheViewEntitysOwnShot_IsWholeInHisEyesAndSilentFromOutside()
    {
        SceneSound sound = new(1, "weapons/shot.wav", 1, 3, 0, 1f, 75, 100, 0f, 0f, 0f, 0f);
        ActiveLoops loops = new() { ViewEntity = 3 };
        loops.Track(sound, 7, walls: loops.Walls.First(applies: false, partway: false, Ahead), loops: false);
        loops.Obscure((-500f, 0f, 0f));
        loops.GainsAt(-500f, 0f, 0f, 1f).ShouldHaveSingleItem().Gain.ShouldBeGreaterThan(0.9f);

        loops.ViewEntity = null;
        loops.Obscure((-500f, 0f, 0f));

        loops.GainsAt(-500f, 0f, 0f, 1f).ShouldHaveSingleItem().Gain.ShouldBe(0f);
    }

    [TestCase("ambient/hum.wav", false, false)]
    [TestCase(")*music/tape.wav", false, true)]
    [TestCase("!HEV_A1", false, true)]
    [TestCase("ambient/hum.wav", true, true)]
    public void Obscure_ALoopOrAStream_IsAskedAgain(string name, bool looping, bool asked)
    {
        int lines = 0;
        ActiveLoops loops = new();
        loops.Walls.Trace = (_, _) =>
        {
            lines++;
            return (1f, false);
        };
        loops.Track(new SceneSound(1, name, 1, 3, 0, 1f, 75, 100, 0f, 0f, 0f, 0f), 7, walls: new WallGain(1f, 1f, 0), loops: looping);

        loops.Walls.BeginFrame(0.01f);
        loops.Obscure((-500f, 0f, 0f));

        (lines > 0).ShouldBe(asked);
    }
}
