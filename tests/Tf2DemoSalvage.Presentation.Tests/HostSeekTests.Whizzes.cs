using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The tracers' near-miss whiz after a seek** (B876 fix 11): only the view knows whom a tracer passes, so its 0.1 s wait is
/// the sound presenter's, decided by a seek's window as playing does.
/// </summary>
public sealed partial class HostSeekTests
{
    /// <summary>The camera that hears the tracers: ten units beside their path.</summary>
    private static readonly FreeCamera Listening = new() { Origin = (250f, 510f, 64f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    /// <summary>The whiz's catalog: one wave.</summary>
    private static readonly Dictionary<string, SoundScriptEntry> WhizScripts = new(StringComparer.Ordinal)
    {
        [TracerWhiz.Sound] = new SoundScriptEntry(
            TracerWhiz.Sound, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["whiz.wav"]),
    };

    /// <summary>
    /// A tracer every four ticks over <paramref name="from"/>..<paramref name="to"/>, each passing <see cref="Listening"/> —
    /// 0.06 s apart, inside the 0.1 s wait, so every other one whizzes and which ones is the wait carried from the first —
    /// clear of the scout, shot by nobody posed: tracers with no map (`BurstEffects.Given`).
    /// </summary>
    private static BurstWorld TracerWorld(int from, int to) =>
        new(
            new Dictionary<string, ParticleSystem>(StringComparer.Ordinal)
            {
                ["bullet_tracer01_red"] = new ParticleSystem("bullet_tracer01_red", [], [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            },
            [.. Enumerable.Range(0, ((to - from) / 4) + 1).Select(at => new ShotTracer(at, 0, from + (at * 4), 1, 50, "bullet_tracer01_red", (0f, 500f, 64f), (500f, 500f, 64f), (1000f, 500f, 64f)))],
            null,
            null,
            static _ => null,
            null,
            WhizScripts);

    /// <summary>A moment source with no pause or slam on its clock, which a step needs to offer anything.</summary>
    private static readonly MomentPresenterTests.StubSource Unpaused = new();

    /// <summary>What a frame's bursts are stepped against at a tick, heard from <see cref="Listening"/>.</summary>
    private static BurstFrame Bursting(int tick, bool seeked = false) =>
        new(null, null, tick, Listening, [], Unpaused, tick, true, false, null, false, false, null, seeked);

    /// <summary>The ticks a playthrough one frame a tick with <see cref="Listening"/> hears a whiz at, from <paramref name="after"/> to <paramref name="through"/>: the played frames' own burst step.</summary>
    private static List<int> PlayedWhizzes(BurstWorld world, int after, int through)
    {
        Seeker played = new(DeckPresenter()) { Playing = true };
        List<int> heard = [];

        for (int tick = played.Timeline.FirstTick; tick <= through; tick++)
        {
            if (played.Frames.Bursts.StepOver(Bursting(tick), world).Count > 0 && tick >= after)
            {
                heard.Add(tick);
            }
        }

        return heard;
    }

    /// <summary>The ticks the seeker's played frames hear a whiz at from its landing, one frame a tick: the landing's own frame first.</summary>
    private static List<int> WhizzesFrom(Seeker seek, BurstWorld world, int landed, int through)
    {
        List<int> heard = [];

        for (int tick = landed; tick <= through; tick++)
        {
            if (seek.Frames.Bursts.StepOver(Bursting(tick, seeked: tick == landed), world).Count > 0)
            {
                heard.Add(tick);
            }
        }

        return heard;
    }

    /// <summary>
    /// **A seek's window decides the whizzes, and its landing hands their wait to the played frames** (B876 fix 11): tracers
    /// every four ticks from 400 pass the camera, so a playthrough hears 400, 408, … 448 and then 456 — 452 is inside 448's
    /// 0.1 s. A cold seek to 450 with that camera meets each in its window (250-449) on its own tick, and the played frames
    /// from the landing hear what the playthrough hears; so does a rewind to 450 after playing to 480, whose window meets the
    /// tracers playing already met. Before, nothing in a pre-roll asked, and the landing went on with a wait that had heard
    /// nothing: 452 whizzed.
    /// </summary>
    [Test]
    public void Seek_TracersWhizzingThroughItsWindow_HandsThePlaythroughsWaitToThePlayedFrames()
    {
        BurstWorld world = TracerWorld(400, 480);
        List<int> played = PlayedWhizzes(world, 450, 480);

        played.ShouldBe([456, 464, 472, 480], "the control: 448 whizzed, so 452 is inside its wait");

        Seeker seek = new(DeckPresenter()) { Playing = true };

        seek.Frames.Bursts.Given = world;
        seek.Frames.CameraAt = static _ => Listening;
        seek.EntitiesOnly();
        seek.Show(450d);

        WhizzesFrom(seek, world, 450, 480).ShouldBe(played, "a cold seek");

        // Back over the tracers played: the window meets each again, as the playthrough did, whatever playing fixed.
        seek.Show(450d);

        WhizzesFrom(seek, world, 450, 480).ShouldBe(played, "a rewind");
    }

    /// <summary>
    /// **A new demo's whiz timer starts at zero** (review round 18, all four seats): `CBulletWhizTimer::LevelInitPreEntity`
    /// sets `m_nextWhizTime = 0` (clientsideeffects_test.cpp:192-195). A tracer passing two ticks after another's whiz is
    /// inside its wait; in a new demo it is the first. The control: with the demo kept, the wait stands.
    /// </summary>
    /// <param name="replaced">Whether a new demo opens after the whiz.</param>
    [TestCase(false, TestName = "DemoOpen_KeptAfterAWhiz_KeepsItsWait")]
    [TestCase(true, TestName = "DemoOpen_SetAfterAWhiz_StartsTheWaitAtZero")]
    public void DemoOpen_AfterAWhiz_ResetsTheWaitOnlyForANewDemo(bool replaced)
    {
        SoundPresenter sound = DeckPresenter();

        SceneSound? Pass(int tick) => sound.Whizzes.Ask(
            ClientClock.None, 0.015d, tick, (0f, 500f, 64f), (500f, 500f, 64f), new Vector3(250f, 510f, 64f), WhizScripts, default);

        Pass(100).ShouldNotBeNull("the control: the tracer passes the listener");

        if (replaced)
        {
            sound.DemoOpen = true;
        }

        (Pass(102) is not null).ShouldBe(replaced);
    }
}
