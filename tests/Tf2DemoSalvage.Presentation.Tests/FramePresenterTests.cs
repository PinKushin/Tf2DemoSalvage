using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The presenter that owns a frame's parts (D92, D214) [no engine counterpart: the composition is this viewer's], over a
/// device a test can read, with no map loaded and with one a test wrote.
/// </summary>
/// <remarks>
/// **What a frame with no map still does, and what a seek asks of the parts.** Each part has its own suite over data a
/// test wrote; this holds what only the owner does.
///
/// **The ORDER the parts run in with a map loaded is held as far as a map with no install reaches**
/// (<see cref="SyntheticMap"/>): the light styles' lightmap, then the decals, then the frame's particles, each seen at
/// the device. **Still not here:** the decals' landing sound before the client's own and the bursts' whiz after — a
/// landing needs a decal material and the bursts need a particle file, and both come out of an install. The paused
/// frames and the sound log hold that part of the order, byte for byte.
/// </remarks>
public sealed class FramePresenterTests
{
    private static readonly FreeCamera AlongX = new() { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f) };

    private static FramePresenter Presenter(IMomentSource? source = null) => Presenter(source, out _);

    private static FramePresenter Presenter(IMomentSource? source, out MomentPresenter moments)
    {
        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        moments = new(moment, new FrameLedger(), NullLogger.Instance) { Source = source };
        SoundPresenter sound = new(
            new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance),
            new ActiveLoops(),
            static _ => null,
            NullLogger.Instance);

        return new FramePresenter(models, moment, moments, sound, NullLogger.Instance, NullLogger.Instance);
    }

    private static ViewFrame Frame(DemoMoments? whole = null, int tick = 4321) =>
        new(whole, null, null, tick, tick, false, false, null, 1280, 720, 0.016f, 0d, true, true, true) { TransportPaused = true };

    /// <remarks>
    /// **The econ effects are decided at the pose, not the draw** (B69 g): the presenter hands the moment its decision and
    /// its clears, so the pose reads a clear made this frame (cdll_client_int.cpp:2193-2239). With no map nothing is decided.
    /// </remarks>
    [Test]
    public void Constructor_TheMoment_DecidesEconEffectsAtItsPose()
    {
        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        SoundPresenter sound = new(
            new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance);

        _ = new FramePresenter(
            models, moment, new MomentPresenter(moment, new FrameLedger(), NullLogger.Instance), sound,
            NullLogger.Instance, NullLogger.Instance);

        (moment.DecideEconParticles is not null, moment.FastCullClearedAt is not null).ShouldBe((true, true));
        Should.NotThrow(() => moment.DecideEconParticles!(new MomentInfo(1d, 1, false, null, null, 0.015f, 54f)));
    }

    /// <remarks>
    /// **A pose that decides nothing leaves nothing decided** (B69 review): a skip's frames, a seek's replay and a map with no
    /// particle systems return before deciding, and the draw offers what the last decision left. Kept, that was a decision
    /// from before the seek, offered again by the next draw. The control: the decision made by hand is there before the pose.
    /// </remarks>
    [Test]
    public void DecideEconParticles_APoseThatDecidesNothing_LeavesNothingToOffer()
    {
        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        SoundPresenter sound = new(
            new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance);
        FramePresenter presenter = new(
            models, moment, new MomentPresenter(moment, new FrameLedger(), NullLogger.Instance), sound,
            NullLogger.Instance, NullLogger.Instance);
        EconParticleHolder worn = new(true, true, false, false, false, true, false, false, null);
        EconParticleItem hat = new(
            40, Wearable: true, Received: null, Dormant: false, EconParticleState.Visible,
            [new EconParticle("superrare_burning1", 0, false, false, false, [null])], worn);

        presenter.Bursts.DecideEconParticles([hat], 1000, landed: true, static _ => true);
        presenter.Bursts.EconDecided.ShouldHaveSingleItem("the control");

        moment.DecideEconParticles!(new MomentInfo(1001d, 1001, false, null, null, 0.015f, 54f));

        presenter.Bursts.EconDecided.ShouldBeEmpty();
    }

    [Test]
    public void DrawOver_WithNoMap_StillHandsTheDeviceTheFramesParticlesOnce()
    {
        FramePresenter frames = Presenter();
        FakeFrameDevice device = new();

        frames.DrawOver(Frame(), AlongX, device);

        device.Particles.ShouldHaveSingleItem().ShouldBeEmpty("no map: no trails, no bursts, no impacts");
        frames.ParticleCounts.ShouldBe((0, 0));
    }

    /// <remarks>
    /// `RenderPlayerSprites` (viewrender.cpp:2140) is every frame's, a skip's included (B549): the device is told once a frame,
    /// empty with no map to hold the materials.
    /// </remarks>
    [Test]
    public void DrawOver_EachFrame_HandsTheDeviceThePlayerSpritesOnce()
    {
        FramePresenter frames = Presenter();
        FakeFrameDevice device = new();

        frames.DrawOver(Frame() with { Speaking = new System.Collections.Generic.HashSet<int> { 3 } }, AlongX, device);
        frames.DrawOver(Frame(), AlongX, device);

        device.PlayerSprites.Count.ShouldBe(2);
        device.PlayerSprites.ShouldAllBe(sprites => sprites.Length == 0, "no map: no speech material");
    }

    /// <remarks>
    /// **The voice icons are gated by the server's ConVars as the drawn host has read them** (B843 review 1): `mp_tournament`
    /// was set to 2, which is not the default (review 2, Sonnet), so a frame before the host has read anything has the
    /// default and one after has 2. Drawing with no demo then lets the values go (Fable).
    /// </remarks>
    [Test]
    public void DrawOver_BeforeAndAfterTheHostReadASet_GatesTheVoiceIconsByItsValues()
    {
        byte[] demo = SyntheticPlayer.DemoOfOnePlayerWithMessagesAt((1, []), (10, [new Core.Net.SetConVarMessage([new("mp_tournament", "2")])]));
        DemoMoments whole = Hosted.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => new ClientEntityList(_ => false), 0.25);
        FramePresenter frames = Presenter(Hosted.On(demo, playback), out MomentPresenter moments);

        frames.DrawOver(Frame(whole, 0), AlongX, new FakeFrameDevice());
        string before = frames.VoiceIconConVars.GetString("mp_tournament");
        playback.AdvanceTo(10, jumped: false).ShouldBeTrue();
        frames.DrawOver(Frame(whole, 10), AlongX, new FakeFrameDevice());
        string after = frames.VoiceIconConVars.GetString("mp_tournament");
        moments.Source = null;
        frames.DrawOver(Frame(), AlongX, new FakeFrameDevice());

        (before, after, frames.VoiceIconConVars.Find).ShouldBe(("0", "2", null));
    }

    /// <remarks>
    /// `cl_drawmonitors` reaches the client-side effects through the device, both ways (B736): with it off no monitor runs
    /// `DrawEffects`, so a camera in play ages nothing twice.
    /// </remarks>
    [Test]
    public void DrawOver_MonitorsOffThenOn_HandsTheImpactsTheDevicesSetting()
    {
        FramePresenter frames = Presenter();
        FakeFrameDevice device = new() { DrawMonitors = false };

        frames.DrawOver(Frame(), AlongX, device);
        bool off = frames.ImpactsDrawMonitors;
        device.DrawMonitors = true;
        frames.DrawOver(Frame(), AlongX, device);

        (off, frames.ImpactsDrawMonitors).ShouldBe((false, true));
    }

    /// <remarks>`r_threaded_particles` reaches the particle fork through the frame, both ways, so a user's 0 is honoured.</remarks>
    [Test]
    public void DrawOver_ThreadedParticlesOffThenOn_SwitchesTheParticleFork()
    {
        FramePresenter frames = Presenter();
        FakeFrameDevice device = new();

        frames.DrawOver(Frame() with { ThreadedParticles = false }, AlongX, device);
        bool off = frames.ParticlesThreaded;
        frames.DrawOver(Frame(), AlongX, device);

        (off, frames.ParticlesThreaded).ShouldBe((false, true));
    }

    [Test]
    public void DrawOver_WithAMapLoaded_UploadsTheLightmapThenTheDecalsThenTheParticles()
    {
        DemoMoments whole = Hosted.OnePlayer();
        LoadedMap map = SyntheticMap.Read(whole.Precached);

        // The light styles are the drawn host's (D283 group G), and so are the decals: a demo of one player and two decals, played
        // past the first.
        byte[] demo = SyntheticEffects.DemoWithLightStyles(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))], [], [], ["m"], [],
            DecalEffectsTests.WorldDecal(20, 100f), DecalEffectsTests.WorldDecal(60, 200f));
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => DecalEffectsTests.Client(map.DecalFaces), 0.25);

        while (playback.Host.PlaybackTick < 40 && !playback.Host.Stopped)
        {
            playback.Host.RunFrame(playback.Host.IntervalPerTick);
        }

        FramePresenter frames = Presenter(Hosted.On(demo, playback));
        FakeFrameDevice device = new();

        frames.LevelInit(map, doPixelVisibility: true);
        frames.DrawOver(Frame(whole) with { Loaded = map, Game = SyntheticMap.NoInstall() }, AlongX, device);

        device.Calls.ShouldBe(
            [nameof(FakeFrameDevice.UpdateLightmap), nameof(FakeFrameDevice.UploadShotDecals), nameof(FakeFrameDevice.SetParticles)],
            "light styles first, because the decals and the particles are lit by them; the particles last, with the impacts joined");
    }

    /// <summary>The lamps count by the drawn host's own `curtime` (B1267), not by the frame's tick, 4,321 here, whose step is another letter.</summary>
    [Test]
    public void DrawOver_WithAMapLoaded_StepsTheLightStylesAtTheHostsCurTime()
    {
        LoadedMap map = SyntheticMap.Read(Hosted.OnePlayer().Precached);
        const string Letters = "abcdefghijklmnopqrstuvwxyz";
        byte[] demo = SyntheticEffects.DemoWithLightStyles(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))], [], [], [Letters], []);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => DecalEffectsTests.Client(map.DecalFaces), 0.25);

        while (playback.Host.PlaybackTick < 40 && !playback.Host.Stopped)
        {
            playback.Host.RunFrame(playback.Host.IntervalPerTick);
        }

        FramePresenter frames = Presenter(Hosted.On(demo, playback));
        frames.LevelInit(map, doPixelVisibility: true);

        frames.DrawOver(Frame() with { Loaded = map, Game = SyntheticMap.NoInstall() }, AlongX, new FakeFrameDevice());

        int step = (int)(playback.Host.CurTime * 10f) % Letters.Length;
        step.ShouldNotBe((int)(4321 * playback.Host.IntervalPerTick * 10f) % Letters.Length, "the control: the frame's tick is at another");
        map.Lighting.StyleScale.ShouldNotBeNull()(0).ShouldBe(step * 22 / 264f);
    }

    /// <remarks>
    /// **The seek is the frame's one decision, and a frame that runs no effects keeps it** (D221): with no trail
    /// definition — every CI run — no burst steps, and the seek waits for the frame that does.
    /// </remarks>
    [Test]
    public void DrawOver_ASeekOnFramesWithNoTrailDefinition_HoldsTheSeekForTheEffects()
    {
        FramePresenter frames = Presenter();
        FakeFrameDevice device = new();

        frames.ShowMomentOver(Frame(tick: 100), 100d, static tick => Frame(tick: (int)tick));
        frames.Skip.ShouldNotBeNull().Skipped.ShouldBeTrue("the control: the first move is a skip");

        frames.DrawOver(Frame(tick: 100), AlongX, device);
        frames.DrawOver(Frame(tick: 100), AlongX, device);

        frames.SeekPending.ShouldBeTrue();
    }

    /// <remarks>
    /// **The CritPower loops read the sound side's own reload decision** (B903 merge review): a seek's landing on a frame
    /// that runs no effects hears the reload count the sound presenter kept, here two — the open and a skip back. Without
    /// the seek no landing is taken and nothing is heard — the control.
    /// </remarks>
    [TestCase(true, 2)]
    [TestCase(false, 0)]
    public void DrawOver_ASeeksLandingWithNoTrailDefinition_HearsTheSoundSidesReloads(bool seek, int heard)
    {
        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance);
        SoundPresenter sound = new(
            new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance),
            new ActiveLoops(),
            static _ => null,
            NullLogger.Instance) { DemoOpen = true };
        FramePresenter frames = new(models, moment, moments, sound, NullLogger.Instance, NullLogger.Instance);
        ScriptWaveDeckConformanceTests.Silent sink = new();

        sound.Update(sink, 100, (0f, 0f, 0f), (0f, -1f, 0f), 1.5d);
        sound.Update(sink, 50, (0f, 0f, 0f), (0f, -1f, 0f), 0.75d);
        sound.Reloads.ShouldBe(2, "the condition: the open and the skip back each reloaded");

        if (seek)
        {
            frames.ShowMomentOver(Frame(tick: 50), 50d, static tick => Frame(tick: (int)tick));
        }

        frames.DrawOver(Frame(tick: 50), AlongX, new FakeFrameDevice());

        frames.CritPowerReloadsHeard.ShouldBe(heard);
    }

    /// <remarks>
    /// **The glow gate fades on `gpGlobals->frametime`** (`GetFractionVisible`, `c_pixel_visibility.cpp:362, 390`), which
    /// `GetFrameTime` answers 0 while paused (B880 review 13d): a paused frame of 0.05 real seconds fades nothing; a playing
    /// one at half speed fades its 0.025 demo seconds, not the real 0.05.
    /// </remarks>
    [TestCase(0d, 0f)]
    [TestCase(0.025d, 0.025f)]
    public void GlowFadeSeconds_AFrameOfRealSecondsAndDemoSeconds_IsTheDemoSeconds(double demoSeconds, float expected) =>
        FramePresenter.GlowFadeSeconds(Frame() with { FrameSeconds = 0.05f, DemoFrameSeconds = demoSeconds }, capture: null).ShouldBe(expected);

    /// <remarks>
    /// **A pending capture is a paused frame and gets a tick of time anyway** (B880 review 14, item 3; B520 for exposure):
    /// TF2 reaches a tick by playing to it, so its glows have had time to fade in; with 0 a `--shot` on a lamp waited for
    /// ever (granary, `--tick 2000`: killed after 180 s). The control is the case above: no capture, 0 stays 0.
    /// </remarks>
    [Test]
    public void GlowFadeSeconds_APausedFrameWhileACaptureWaits_IsTheCapturesTick() =>
        FramePresenter.GlowFadeSeconds(Frame() with { DemoFrameSeconds = 0d }, capture: 0.015f).ShouldBe(0.015f);

    /// <remarks>A new demo's first move is a skip: it does not move from the last demo's tick (D221).</remarks>
    [Test]
    public void ShowMomentOver_ANewDemoAtTheSameTickAndJumpCount_IsASkip()
    {
        FramePresenter frames = Presenter();
        DemoMoments next = Hosted.OnePlayer();

        frames.ShowMomentOver(Frame(tick: 500), 500d, static tick => Frame(tick: (int)tick), jumps: 1);
        int skips = frames.Skip.ShouldNotBeNull().Skips;

        frames.ShowMomentOver(Frame(next, 500), 500d, tick => Frame(next, (int)tick), jumps: 1);

        frames.Skip.ShouldNotBeNull().Skips.ShouldBe(skips + 1);
    }

    [Test]
    public void Take_OneMove_AnswersEachReaderOnce()
    {
        FrameSkip move = new(100, Generation: 3, Skips: 1) { Skipped = true };
        (int, int) particles = default;
        (int, int) sound = default;

        (move.Take(ref particles), move.Take(ref particles), move.Take(ref sound)).ShouldBe((true, null, true));
    }

    /// <remarks>
    /// **A reader sees a skip it missed**: the opening state's jump and the frame's played step both come before the
    /// sound runs. Measured: the sound read only the played step, called the 20,000-tick jump playing, and started
    /// every sound since tick 0 — 2,159 ms over the run's first three frames at 8x, against 23 ms on main.
    /// </remarks>
    [Test]
    public void ShowMomentOver_AJumpThenAPlayedStepBeforeTheReader_StillReadsTheJump()
    {
        FramePresenter frames = Presenter();
        (int, int) sound = default;

        frames.ShowMomentOver(Frame(tick: 400), 400d, static tick => Frame(tick: (int)tick), jumps: 1);
        frames.Skip!.Take(ref sound);
        frames.ShowMomentOver(Frame(tick: 20000), 20000d, static tick => Frame(tick: (int)tick), jumps: 2);
        frames.ShowMomentOver(Frame(tick: 20053), 20053d, static tick => Frame(tick: (int)tick), jumps: 2);

        FrameSkip last = frames.Skip.ShouldNotBeNull();

        last.Skipped.ShouldBeFalse("the control: the last move was played");
        last.Take(ref sound).ShouldBe(true);
    }

    [Test]
    public void Pick_OfAFrame_IsAskedWithTheFramesTickAndSize()
    {
        FramePresenter frames = Presenter();

        frames.Pick("640 360", Frame(tick: 777), AlongX).ShouldNotBeNull().ShouldStartWith("pick (640 360) at tick 777 from (0 0 0) ");
        frames.Pick("640 360", Frame(), null).ShouldBeNull("no frame has been drawn");
        frames.Pick(null, Frame(), AlongX).ShouldBeNull();
    }

    [Test]
    public void WithIdTargets_WithNoMap_ClearsTheTargetAndNeverAsksForTheEye()
    {
        FramePresenter frames = Presenter();
        HudState looking = new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 125, Alive: true) { IdTarget = 9 };
        int asked = 0;

        HudState state = frames.WithIdTargets(
            looking,
            100,
            Frame(Hosted.OnePlayer()),
            () =>
            {
                asked++;

                return AlongX;
            });

        state.IdTarget.ShouldBeNull();
        asked.ShouldBe(0);
    }
}
