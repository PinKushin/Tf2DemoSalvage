using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

using EyesTick = Tf2DemoSalvage.Core.Tests.SyntheticPlayer.RecorderEyesTick;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The recorder's eyes where the host's frame asks for them (B1106): `SetUpViews`' `CalcView` (`view.cpp:676`) with what his packets sent,
/// interpolated as `C_BasePlayer`'s constructor registers it (`c_baseplayer.cpp:420-422`), and the `Shake` messages of the demo.
/// </summary>
public sealed class DemoHostEyesConformanceTests
{
    private const float Interval = 0.015f;

    private static readonly ClientInterp TwoTicks = new(0.03f, 0f, 66f);

    /// <summary>His punch and his eye height as sent, on his recorded feet and his `pl.v_angle`.</summary>
    [Test]
    public void RecorderEyes_APunchSent_KicksTheView()
    {
        SortedDictionary<int, EyeView?> views = Play(Demo(40, static _ => new EyesTick(65f, (-3f, 0.5f, 2f))));

        EyeView view = views[30].ShouldNotBeNull();
        Vector3.Distance(view.Origin, new Vector3(100f, 200f, 65f)).ShouldBeLessThan(0.001f);
        view.Angles.Pitch.ShouldBe(-3f, 0.001f);
        view.Angles.Yaw.ShouldBe(20.5f, 0.001f);
        view.Angles.Roll.ShouldBe(2f, 0.001f);
    }

    /// <summary>
    /// Both are `LATCH_SIMULATION_VAR`s: with `cl_predict` off, what jumps from one packet to the next is crossed in between, two ticks late
    /// here. A frame half a tick long lands between two packets' values. (Predicted, the commands latch them:
    /// <see cref="ClientEntityPredictionConformanceTests"/>.)
    /// </summary>
    [Test]
    public void RecorderEyes_APunchAndADuckBetweenPackets_AreInterpolated()
    {
        SetConVarMessage unpredicted = new([new("sv_client_predict", "0")]);
        byte[] demo = Demo(
            40, tick => (tick < 20 ? new EyesTick(65f) : new EyesTick(45f, (-4f, 0f, 0f))) with { Messages = tick == 1 ? [unpredicted] : null });

        List<EyeView> crossed = [.. Frames(demo, Interval / 2f).Where(static view => view.Angles.Pitch is < -0.01f and > -3.99f)];

        // Halfway from 65 to 45 after a stretch at 65, the hermite is at 57.5; an angle takes no hermite (`Lerp_Hermite`, `lerp_functions.h`), so -2.
        EyeView halfway = crossed.ShouldHaveSingleItem();
        halfway.Origin.Z.ShouldBe(57.5f, 0.001f);
        halfway.Angles.Pitch.ShouldBe(-2f, 0.001f);
    }

    /// <summary>A shake of the demo's moves his view from its packet until it ends, and SourceTV's view, which is not his, never.</summary>
    [Test]
    public void RecorderEyes_AShakeInTheDemo_ShakesUntilItsEnd()
    {
        SortedDictionary<int, EyeView?> views = Play(Shaken(sourceTv: false));

        Shake(views[19]).ShouldBe(0f, "the control: before it");
        Enumerable.Range(22, 15).Max(tick => Shake(views[tick])).ShouldBeGreaterThan(1f);

        // Started at 20, 0.3 s: 20 ticks.
        Shake(views[43]).ShouldBe(0f);
        Play(Shaken(sourceTv: true)).Values.ShouldAllBe(static view => view == null);
    }

    /// <summary>
    /// What an observer's camera and anyone else asking takes for his `GetViewOffset()` is the interpolated member too (`c_baseplayer.cpp:1779`):
    /// the players the host hands on have him at the same 57.5 between the packets of 65 and of 45.
    /// </summary>
    [Test]
    public void PlayersNow_AnEyeHeightBetweenPackets_IsInterpolated()
    {
        SetConVarMessage unpredicted = new([new("sv_client_predict", "0")]);
        byte[] demo = Demo(40, tick => new EyesTick(tick < 20 ? 65f : 45f, Messages: tick == 1 ? [unpredicted] : null));
        List<float> between = [];
        using DemoHost host = Host(demo);

        while (!host.Stopped)
        {
            host.RunFrame(Interval / 2f);
            between.AddRange(host.PlayersNow().Select(static player => player.ViewOffsetZ ?? 0f).Where(static height => height is > 45.01f and < 64.99f));
        }

        between.ShouldHaveSingleItem().ShouldBe(57.5f, 0.001f);
    }

    /// <summary>A new level ends the shake that runs (`CViewEffects::LevelInit`, `view_effects.cpp:192-196`).</summary>
    [Test]
    public void RecorderEyes_ANewLevelDuringAShake_EndsIt()
    {
        SortedDictionary<int, EyeView?> views = Play(Shaken(sourceTv: false, newLevel: 28));

        Enumerable.Range(22, 5).Max(tick => Shake(views[tick])).ShouldBeGreaterThan(1f, "the control: it ran");
        Enumerable.Range(30, 8).Max(tick => Shake(views[tick])).ShouldBe(0f);
    }

    /// <summary>While he observes the view is `CalcObserverView`'s, and his own eyes are nobody's.</summary>
    [Test]
    public void RecorderEyes_WhileHeObserves_AreNone()
    {
        SortedDictionary<int, EyeView?> views = Play(Demo(40, static tick => new EyesTick(65f, ObserverMode: tick < 20 ? 0 : ObserverModes.InEye)));

        (views[15] is null, views[30] is null).ShouldBe((false, true));
    }

    /// <summary>
    /// Sixteen up in a tick is climbed at 150 a second, 2.25 a tick, on ground that stands still (`SmoothViewOnStairs`), and as much again for
    /// each flag arrow the HUD painted, whose own `CalcView` steps it too (`tf_hud_flagstatus.cpp:167-180`). There is no climb in the air, nor on
    /// ground that moves (`GetMoveType() == MOVETYPE_NONE`, `baseplayer_shared.cpp:1454`; 7 is `MOVETYPE_PUSH`). The world is ground.
    /// </summary>
    /// <param name="ground">The entity he stands on; null for none.</param>
    /// <param name="moveType">Its `movetype`.</param>
    /// <param name="painted">How many arrows the HUD paints.</param>
    /// <param name="each">How much he climbs a frame; null for all at once.</param>
    [TestCase(1, 0, 0, 2.25f)]
    [TestCase(1, 0, 1, 4.5f)]
    [TestCase(0, 0, 0, 2.25f)]
    [TestCase(1, 7, 0, null)]
    [TestCase(null, 0, 0, null)]
    public void RecorderEyes_AStepUp_IsClimbed(int? ground, int moveType, int painted, float? each)
    {
        SortedDictionary<int, EyeView?> views = Play(
            Demo(60, tick => new EyesTick(65f, Z: tick < 20 ? 0f : 16f, Ground: ground, MoveType: moveType)), painted);

        float Behind(int tick) => views[tick]!.Value.Origin.Z - 65f;
        List<float> climbing = [.. Enumerable.Range(20, 20).Select(Behind).Where(static z => z is > 0f and < 16f)];
        (climbing.Count > 2).ShouldBe(each is not null);
        climbing.Zip(climbing.Skip(1), static (one, next) => next - one).ShouldAllBe(climbed => MathF.Abs(climbed - (each ?? 0f)) < 0.01f);
        Behind(50).ShouldBe(16f, 0.001f);
    }

    /// <summary>A seek into the shake stands where playing there stood (D270), and a paused frame leaves it where it was (D279).</summary>
    [Test]
    public void Seek_IntoAShake_ShowsWhatPlayingShowed()
    {
        byte[] file = Shaken(sourceTv: false);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(file), SyntheticDemo.DefaultProtocol, TwoTicks, static _ => new ClientEntityList(static _ => false),
            snapshotSeconds: 0.05, view: () => View(file));
        Dictionary<int, (EyeView? View, (Vector3 Offset, float Angle) Shake)> played = [];
        while (!playback.Host.Stopped)
        {
            playback.RunFrame(Interval, ViewGates.Drawn);
            played[playback.Host.PlaybackTick] = (playback.Host.RecorderEyes, playback.Host.Shake);
        }

        played[25].Shake.Offset.Length().ShouldBeGreaterThan(0f);
        foreach (int tick in (int[])[35, 22, 28, 12])
        {
            playback.Seek(tick, Interval, ViewGates.Drawn);
            (playback.Host.RecorderEyes, playback.Host.Shake).ShouldBe(played[playback.Host.PlaybackTick], $"tick {tick}");
        }

        // Paused in the shake, drawn three times, and played on.
        playback.Seek(25, Interval, ViewGates.Drawn);
        int paused = playback.Host.PlaybackTick;
        for (int drawn = 0; drawn < 3; drawn++)
        {
            playback.DrawPaused(true);
            playback.Render(ViewGates.Drawn);
            (playback.Host.RecorderEyes, playback.Host.Shake).ShouldBe(played[paused]);
        }

        playback.DrawPaused(false);
        playback.RunFrame(Interval, ViewGates.Drawn);
        (playback.Host.RecorderEyes, playback.Host.Shake).ShouldBe(played[paused + 1]);
    }

    private static float Shake(EyeView? view) => Vector3.Distance(view!.Value.Origin, new Vector3(100f, 200f, 65f));

    /// <summary>`SHAKE_START` of 16 units, 40 a second, for 0.3 s, in the packet of tick 20, and perhaps a second `svc_ServerInfo`.</summary>
    private static byte[] Shaken(bool sourceTv, int? newLevel = null)
    {
        Dictionary<int, IReadOnlyList<INetMessage>> messages = new() { [20] = [SyntheticPlayer.ShakeStart(16f, 40f, 0.3f)] };
        if (newLevel is { } level)
        {
            messages[level] = [SyntheticPlayer.ServerInfo(Interval, playerSlot: 0, sourceTv: sourceTv)];
        }

        return Demo(60, tick => new EyesTick(65f, Messages: messages.GetValueOrDefault(tick)), sourceTv);
    }

    private static byte[] Demo(int lastTick, Func<int, EyesTick> at, bool sourceTv = false) => SyntheticPlayer.DemoOfRecorderEyes(lastTick, sourceTv, at);

    private static DemoPlayer View(byte[] file)
    {
        DemoPreRead read = DemoPreRead.Read(file);
        return new DemoPlayer(read, read.Interpolation(TwoTicks));
    }

    private static SortedDictionary<int, EyeView?> Play(byte[] file, int painted = 0)
    {
        SortedDictionary<int, EyeView?> views = [];
        using DemoHost host = Host(file, painted);
        while (!host.Stopped)
        {
            host.RunFrame(Interval);
            views[host.PlaybackTick] = host.RecorderEyes;
        }

        return views;
    }

    private static List<EyeView> Frames(byte[] file, float seconds)
    {
        List<EyeView> views = [];
        using DemoHost host = Host(file);
        while (!host.Stopped)
        {
            host.RunFrame(seconds);
            if (host.RecorderEyes is { } view)
            {
                views.Add(view);
            }
        }

        return views;
    }

    private static DemoHost Host(byte[] file, int painted = 0) => new(
        SyntheticDemo.Synced(file), SyntheticDemo.DefaultProtocol, TwoTicks,
        _ => new ClientEntityList(static _ => false) { PaintedCalcViews = _ => painted }, view: View(file));
}
