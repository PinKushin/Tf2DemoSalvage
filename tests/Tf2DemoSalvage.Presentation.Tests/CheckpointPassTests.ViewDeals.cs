using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **What the view deals, after a seek** (B876 fix 11): the view's own deals before an in-place adoption under another camera
/// (L4), and the tracers' near-miss whiz, whose 0.1 s wait a seek's pre-roll and the checkpoint pass decide as playing does.
/// </summary>
public sealed partial class CheckpointPassTests
{
    /// <summary>The demo's blasts, each sounding the world's bullet impact: a script the pass deals and the view's landings deal too.</summary>
    private static string Impact(SceneExplosion blast) => LandingScript;

    /// <summary>A presenter that only deals, as the pass's does, its demo's blasts sounding <see cref="Impact"/>.</summary>
    private static SoundPresenter ImpactDeals() => SoundPresenter.DealsOnly(SharedPresenter().Scripts!, explosionSound: Impact);

    /// <summary>
    /// The client bullets landing on the world, heard only by the view: after the approximate landing at 450, before the
    /// checkpoint at 665, between the schedule's impacts — 533 the window's first tick after 532, which a frame crossing the
    /// checkpoint at 666 forgot before the merge read it (B876 review 10, Gemini, Fable L1).
    /// </summary>
    private static readonly int[] ViewLandings = [533, 560, 600, 640];

    /// <summary>A sound presenter whose demo's blasts deal the landing's own script (<see cref="Impact"/>).</summary>
    private static SoundPresenter SharedPresenter()
    {
        SoundPresenter sound = LandingPresenter();

        sound.ExplosionSound = Impact;

        return sound;
    }

    /// <summary>The decals' synthetic map, a client bullet landing at each of <see cref="ViewLandings"/>.</summary>
    private static DecalContent ViewLandingMap(SoundPresenter sound) =>
        DecalEffectsTests.Content([.. ViewLandings.Select(static (tick, bullet) => DecalEffectsTests.Pellet(bullet) with { Tick = tick, BrushOnly = true })]) with
        {
            Scripts = sound.Scripts!.Entries,
        };

    /// <summary>The tick the HUD asks for the landings' script: the view's too, between two of them.</summary>
    private const int HudTick = 610;

    /// <summary>The HUD's script sound at <see cref="HudTick"/>, asked by the frame that reaches it, before its update as a paint asks.</summary>
    /// <param name="seeker">The seek or the playthrough.</param>
    /// <param name="before">The tick the last frame showed.</param>
    /// <param name="tick">The tick this frame shows.</param>
    private static void HearTheHud(Seeker seeker, int before, int tick)
    {
        if (before < HudTick && tick >= HudTick)
        {
            seeker.Frames.HudSound(HudTick, LandingScript, hudReplaying: false);
        }
    }

    /// <summary>
    /// **L4: an adoption in place under another camera keeps the view's deals** (B876 fix 11): an approximate seek to 450
    /// watched with a camera other than the demo's, played on two and a half ticks a frame, hears three client bullets land at
    /// 560, 600 and 640 and the HUD ask for their script at 610 — a script the camera-free pass also deals, at 550, 570, …
    /// 650. The frame crossing 665 adopts the pass's
    /// deck; from there every frame's deck is the deck a playthrough one frame a tick with that view leaves at that tick: the
    /// camera-free deck at 532, then the window's deals of both halves in the playthrough's order. The control: the pass's
    /// camera-free deck at 665 is not the playthrough's, so dropping the view's deals reddens it. At three ticks a frame the
    /// crossing frame is 666, past the checkpoint: red before review 10's fix, the frame's own forgetting having dropped the
    /// landing at 533 before the merge.
    /// </summary>
    /// <param name="step">Ticks a frame: 2.5 crosses the checkpoint on its tick, 3 a tick past it.</param>
    [TestCase(2.5d)]
    [TestCase(3d)]
    public void Seek_ApproximateUnderAnotherCameraWithViewDealsBeforeTheCheckpoint_AdoptsThePlaythroughsDeck(double step)
    {
        Dictionary<int, string> played = [];
        SoundPresenter playedSound = SharedPresenter();
        using DemoPlayback playing = Walked();
        Seeker player = new(playedSound, playback: playing) { Playing = true };
        FakeFrameDevice playedDevice = new();

        player.Frames.Decals.Given = ViewLandingMap(playedSound);
        player.EntitiesOnly();

        for (int tick = player.Timeline.FirstTick; tick <= 760; tick++)
        {
            if (tick == player.Timeline.FirstTick)
            {
                player.Show(tick);
            }
            else
            {
                player.Play(tick);
            }

            HearTheHud(player, tick - 1, tick);
            Landed(player, playedSound, tick, playedDevice);
            played[tick] = playedSound.SaveDeck().Waves.Fingerprint();
        }

        SoundPresenter sound = SharedPresenter();
        using ManualResetEventSlim gate = new();
        using DemoPlayback playback = Walked();
        Seeker seek = new(sound, playback: playback) { Playing = true };
        FakeFrameDevice device = new();
        using CheckpointPass pass = new(
            seek.Timeline,
            token =>
            {
                gate.Wait(token);
                return Pipe.Over(DemoTimeline.Build(Bytes)).Posing with { Deals = ImpactDeals(), Heard = static _ => BytesHeard.Value };
            },
            NullLogger.Instance);

        seek.Frames.Decals.Given = ViewLandingMap(sound);
        seek.Frames.CameraAt = static _ => Beside;
        seek.EntitiesOnly();
        seek.Frames.Follow(pass);
        seek.Show(450d);
        Landed(seek, sound, 450, device);
        seek.Frames.Approximate.ShouldBeTrue("the control: drawn ahead of the pass");

        gate.Set();
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");

        pass.Into.SoundsAt(665).ShouldBeOfType<SavedDeals>().Waves.Fingerprint().ShouldNotBe(played[665], "the control: the view's landings are in the playthrough's deck");

        int compared = 0;

        foreach (double shown in Enumerable.Range(1, (int)(310d / step)).Select(frame => 450d + (frame * step)))
        {
            seek.Frames.StepSkip(seek.Frame(shown)).ShouldBeFalse();
            seek.Play(shown);
            HearTheHud(seek, (int)(shown - step), (int)shown);
            Landed(seek, sound, (int)shown, device);

            seek.Frames.Approximate.ShouldBe(shown < 665d, $"exact from 665 on, at {shown}");

            if (shown >= 665d)
            {
                sound.SaveDeck().Waves.Fingerprint().ShouldBe(played[(int)shown], $"the playthrough's deck at {shown}");
                compared++;
            }
        }

        compared.ShouldBeGreaterThan(30, "the control: the frames after the adoption deal on (670, 690, …)");
    }

    /// <summary>A prop of the world whose sequence fires `AE_CL_PLAYSOUND`: the camera-free pass hears it.</summary>
    private const int WorldProp = 9;

    /// <summary>The tick the animation events below fire on: inside the window before the checkpoint at 665, between two impacts.</summary>
    private const int EventTick = 600;

    /// <summary>`AE_CL_PLAYSOUND` fired by <paramref name="entity"/>, naming <paramref name="script"/>: by default the landings' (<see cref="LandingScript"/>), the schedule's too.</summary>
    private static FiredAnimationEvent PlaySoundOn(int entity, string script = LandingScript) =>
        new(entity, new StudioEvent(0.5f, SoundPresenter.PlaySoundEvent, StudioEvent.ClientType, script), (0f, 0f, 0f));

    /// <summary>
    /// The tie's script: the explosions' three waves, which the landings' schedule never deals, so the two tied deals alone
    /// move its flags and the order they leave lasts past the checkpoint (on the schedule's script a later impact's reset
    /// brings both orders to one deck by 665, measured: no tick from 534 to 664 differs there).
    /// </summary>
    private const string TiedScript = ScriptWaveDeckConformanceTests.Script;

    /// <summary>No map, no install, no corpse: where the frame's client sounds are stepped.</summary>
    private static readonly ClientSoundWorld NoSoundWorld =
        new(null, null, null, new VphysicsSurfaceProps([]), new Dictionary<int, Vector3>());

    /// <summary>
    /// One played frame at <paramref name="tick"/> through the sound presenter's production steps: the client sounds of the
    /// events the pose fired (<see cref="SoundPresenter.StepClientSoundsOver"/>, as `StepClientSounds` calls it), then the
    /// update that deals them with the host's.
    /// </summary>
    /// <param name="sound">The presenter playing.</param>
    /// <param name="tick">The tick played.</param>
    /// <param name="fired">The events the frame's pose fired.</param>
    /// <param name="heard">What the demo's host read; null for <see cref="Bytes"/>'s.</param>
    private static void PlayFrame(SoundPresenter sound, int tick, FiredAnimationEvent[] fired, HostReads? heard = null)
    {
        FakePosedEntities models = new();

        models.Fired.AddRange(fired);
        sound.StepClientSoundsOver(new ClientSoundFrame(null, null, null, tick, Vector3.Zero, null, tick, true, false, 0.015d), NoSoundWorld, models);
        sound.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, host: heard ?? BytesHeard.Value);
    }

    /// <summary>The deck after each tick of a playthrough one frame a tick from 100 to 760, each frame's pose firing <paramref name="fired"/>'s events.</summary>
    private static Dictionary<int, string> PlayedWith(Func<int, FiredAnimationEvent[]> fired)
    {
        SoundPresenter sound = SharedPresenter();
        Dictionary<int, string> decks = [];

        for (int tick = 100; tick <= 760; tick++)
        {
            PlayFrame(sound, tick, fired(tick));
            decks[tick] = sound.SaveDeck().Waves.Fingerprint();
        }

        return decks;
    }

    /// <summary>
    /// The decks of an approximate seek to 450 played one frame a tick — each frame's pose firing <paramref name="fired"/>'s
    /// events — that adopts in place, under another camera than the demo's, the checkpoint at 665 of a camera-free pass whose
    /// ticks fired <paramref name="passFired"/>'s; each from 666 to 760.
    /// </summary>
    private static (SavedDeals Checkpoint, Dictionary<int, string> Decks) AdoptedWith(
        Func<int, FiredAnimationEvent[]> fired, Func<int, FiredAnimationEvent[]> passFired)
    {
        SoundPresenter pass = ImpactDeals();

        for (int tick = 100; tick <= 665; tick++)
        {
            pass.EmitAnimationSounds(tick, passFired(tick), null);
            pass.DealOnly(tick, BytesHeard.Value);
        }

        SavedDeals checkpoint = pass.SaveDeck();
        SoundPresenter sound = SharedPresenter();
        Dictionary<int, string> decks = [];

        for (int tick = 450; tick <= 760; tick++)
        {
            if (tick == 666)
            {
                sound.AdoptCheckpointDeck(checkpoint, 665);
            }

            PlayFrame(sound, tick, fired(tick));

            if (tick > 665)
            {
                decks[tick] = sound.SaveDeck().Waves.Fingerprint();
            }
        }

        return (checkpoint, decks);
    }

    /// <summary>
    /// **The tie rule** (B876 fix 12, L4): a world prop and the first-person viewmodel fire `AE_CL_PLAYSOUND` of one script
    /// (<see cref="TiedScript"/>) at 600, a key `InFrameOrder` cannot split (both `Simulate`, no temp entity, place 0). Its stable sort keeps the
    /// emission order, and the frame emits the world's first — `MomentScene.Pose` poses the world (`_models.Instances`)
    /// before `AddViewmodel` — so the camera-free deal comes before the view's. An approximate seek adopting the camera-free
    /// pass's checkpoint at 665 in place under another camera deals the two in that order again, and from 666 every deck is
    /// the playthrough's. The control: a playthrough whose frame emitted the viewmodel's first leaves another deck, so the
    /// tie's order decides it.
    /// </summary>
    [Test]
    public void Seek_ACameraFreeAndAViewDealTiedInOneTickBeforeTheCheckpoint_AdoptsThePlaythroughsDeck()
    {
        static FiredAnimationEvent[] Tied(int tick) =>
            tick == EventTick ? [PlaySoundOn(WorldProp, TiedScript), PlaySoundOn(ViewmodelScene.ArmsEntityIndex, TiedScript)] : [];

        Dictionary<int, string> played = PlayedWith(Tied);
        Dictionary<int, string> reversed = PlayedWith(static tick => [.. Enumerable.Reverse(Tied(tick))]);

        reversed[665].ShouldNotBe(played[665], "the control: the tie's order decides the deck");

        (SavedDeals checkpoint, Dictionary<int, string> adopted) = AdoptedWith(
            Tied, static tick => tick == EventTick ? [PlaySoundOn(WorldProp, TiedScript)] : []);

        checkpoint.Waves.Fingerprint().ShouldNotBe(played[665], "the control: the viewmodel's deal is in the playthrough's deck");
        adopted.Count.ShouldBe(95);

        foreach ((int tick, string deck) in adopted)
        {
            deck.ShouldBe(played[tick], $"the playthrough's deck at {tick}");
        }
    }

    /// <summary>
    /// **A first-person viewmodel's `AE_CL_PLAYSOUND` is the view's deal** (B876 fix 12, L4): the arms fire one at 600, in the
    /// window before the checkpoint at 665, naming the script the camera-free pass deals at 550, 570, … 650. Tagged as the
    /// view's where it is emitted (`ViewmodelScene.ArmsEntityIndex`), it is logged by the seek's played frames and dealt again
    /// onto the camera-free checkpoint's deck when the seek adopts it in place under another camera; from 666 every deck is
    /// the playthrough's. The control: the checkpoint's own deck is not the playthrough's.
    /// </summary>
    [Test]
    public void Seek_AViewmodelsPlaySoundBeforeTheCheckpoint_AdoptsThePlaythroughsDeck()
    {
        Dictionary<int, string> played = PlayedWith(static tick => tick == EventTick ? [PlaySoundOn(ViewmodelScene.ArmsEntityIndex)] : []);

        (SavedDeals checkpoint, Dictionary<int, string> adopted) = AdoptedWith(
            static tick => tick == EventTick ? [PlaySoundOn(ViewmodelScene.ArmsEntityIndex)] : [],
            static _ => []);

        checkpoint.Waves.Fingerprint().ShouldNotBe(played[665], "the control: the viewmodel's deal is in the playthrough's deck");
        adopted.Count.ShouldBe(95);

        foreach ((int tick, string deck) in adopted)
        {
            deck.ShouldBe(played[tick], $"the playthrough's deck at {tick}");
        }
    }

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
    /// clear of the scout, shot by nobody posed: tracers with no map (`BurstEffects.Given`, as `DecalEffects.Given`).
    /// </summary>
    private static BurstWorld TracerWorld(int from, int to) =>
        new(
            new Dictionary<string, ParticleSystem>(StringComparer.Ordinal)
            {
                ["bullet_tracer01_red"] = new ParticleSystem("bullet_tracer01_red", [], [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            },
            [.. Enumerable.Range(0, ((to - from) / 4) + 1).Select(static at => at).Select(at => new ShotTracer(at, 0, from + (at * 4), 1, 50, "bullet_tracer01_red", (0f, 500f, 64f), (500f, 500f, 64f), (1000f, 500f, 64f)))],
            null,
            null,
            static _ => null,
            null,
            WhizScripts);

    /// <summary>What a frame's bursts are stepped against at a tick, heard from <paramref name="camera"/>, else <see cref="Listening"/>.</summary>
    private static BurstFrame Bursting(Seeker seeker, int tick, bool seeked = false, FreeCamera? camera = null) =>
        new(seeker.Timeline, null, null, tick, camera ?? Listening, [], null, tick, true, false, null, false, false, null, false, seeked);

    /// <summary>The ticks a playthrough one frame a tick with <see cref="Listening"/> hears a whiz at, from <paramref name="after"/> to <paramref name="through"/>: the played frames' own burst step.</summary>
    private static List<int> PlayedWhizzes(BurstWorld world, int after, int through) => PlayedWhizzes(world, after, through, static _ => Listening);

    /// <summary>The same, heard from the camera <paramref name="cameraAt"/> gives each tick.</summary>
    private static List<int> PlayedWhizzes(BurstWorld world, int after, int through, Func<int, FreeCamera> cameraAt)
    {
        Seeker played = new(DeckPresenter()) { Playing = true };
        List<int> heard = [];

        for (int tick = played.Timeline.FirstTick; tick <= through; tick++)
        {
            if (played.Frames.Bursts.StepOver(Bursting(played, tick, camera: cameraAt(tick)), world).Count > 0 && tick >= after)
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
            if (seek.Frames.Bursts.StepOver(Bursting(seek, tick, seeked: tick == landed), world).Count > 0)
            {
                heard.Add(tick);
            }
        }

        return heard;
    }

    /// <summary>
    /// **A seek's window decides the whizzes, and its landing hands their wait to the played frames** (B876 fix 11): tracers
    /// every four ticks from 400 pass the camera, so a playthrough hears 400, 408, … 448 and then 456 — 452 is inside 448's
    /// 0.1 s. A cold seek to 450 with that camera meets each in its window (317-449) on its own tick, through the pre-roll
    /// deck's wait, and the played frames from the landing hear what the playthrough hears; so does a rewind to 450 after
    /// playing to 480, whose window meets the tracers playing already met. Before, nothing in a pre-roll asked, and the
    /// landing went on with a wait that had heard nothing: 452 whizzed.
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
    /// **The pass's light ticks decide the whizzes the demo's camera hears, and a checkpoint keeps their wait** (B876 fix
    /// 11): tracers every four ticks from 380 to 640 pass the demo's own camera, so a playthrough with it whizzes at 380 + 8k
    /// — 396 the last before the checkpoint at 399, whose wait runs past 400. A seek to 604 watched with the demo's camera
    /// restores 399, poses its light ticks (400-470) under the pass's shots and its window (471-603) after them, and the
    /// played frames from the landing hear 604, 612, … as the playthrough does. A checkpoint that kept no wait would whiz at
    /// 400, and light ticks that heard none would leave the window to start the chain at 472: either shifts every later one
    /// by four ticks, 600, 608, ….
    /// </summary>
    [Test]
    public void Seek_FromACheckpointWithTheDemosCamera_HearsThePlaythroughsWhizzes()
    {
        BurstWorld world = TracerWorld(380, 640);
        List<int> played = PlayedWhizzes(world, 604, 640);

        played.ShouldBe([604, 612, 620, 628, 636], "the control: 596 whizzed, and the chain runs from 380");

        DemoShot shot = new(Listening, FirstPerson: false, Followed: null);
        Seeker seek = new(DeckPresenter()) { Playing = true };
        using CheckpointPass pass = new(
            seek.Timeline,
            _ =>
            {
                Pipe pipe = Pipe.Over(DemoTimeline.Build(Bytes));
                BurstEffects bursts = new(new ParticleEffects(), pipe.Models, new BulletStrikes(pipe.Models, NullLogger.Instance), NullLogger.Instance)
                {
                    Given = world,
                };

                return pipe.Posing with
                {
                    Camera = _ => shot,
                    Deals = DeckDeals(),
                    Heard = static _ => BytesHeard.Value,
                    ViewDeals = DeckDeals(),
                    Whizzes = (tick, camera, gate) => bursts.WhizzesAt(
                        FramePresenter.LightBurstFrame(pipe.Posing.Timeline, null, null, tick, camera, pipe.Moments.Source, null), gate),
                };
            },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        seek.Frames.Bursts.Given = world;
        seek.Frames.CameraAt = static _ => Listening;
        seek.EntitiesOnly();
        seek.Frames.Follow(pass);
        seek.Show(604d);

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 204 ticks before 604").ShouldBe(1, "the control: from the checkpoint at 399");
        WhizzesFrom(seek, world, 604, 640).ShouldBe(played);
    }

    /// <summary>
    /// **A tracer fired on the restored checkpoint's tick is not judged again** (B876 review 10, Grok): tracers every four ticks
    /// from 399, the demo's camera far from them through 399 and beside them from 400. The playthrough met 399's tracer on its
    /// own tick with the far camera — no whiz — so its chain runs from 403 (403 + 8k, 611 the first after 604). A seek to 604
    /// restores the checkpoint at 399 and its pre-roll from 400 met that tracer again a tick late, now with the near camera, and
    /// whizzed: the chain ran from 399, 607 the first after 604. Red with the restored tick's tracers heard again.
    /// </summary>
    [Test]
    public void Seek_ATracerFiredOnTheRestoredTick_IsNotWhizzedAgain()
    {
        FreeCamera far = new() { Origin = (250f, 5000f, 64f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        FreeCamera CameraAt(double tick) => tick < 400 ? far : Listening;
        BurstWorld world = TracerWorld(399, 640);
        List<int> played = PlayedWhizzes(world, 604, 640, tick => CameraAt(tick));

        played.ShouldBe([611, 619, 627, 635], "the control: 399's tracer passed the far camera, the chain from 403");

        Seeker seek = new(DeckPresenter()) { Playing = true };
        using CheckpointPass pass = new(
            seek.Timeline,
            _ =>
            {
                Pipe pipe = Pipe.Over(DemoTimeline.Build(Bytes));
                BurstEffects bursts = new(new ParticleEffects(), pipe.Models, new BulletStrikes(pipe.Models, NullLogger.Instance), NullLogger.Instance)
                {
                    Given = world,
                };

                return pipe.Posing with
                {
                    Camera = tick => new DemoShot(CameraAt(tick), FirstPerson: false, Followed: null),
                    Deals = DeckDeals(),
                    Heard = static _ => BytesHeard.Value,
                    ViewDeals = DeckDeals(),
                    Whizzes = (tick, camera, gate) => bursts.WhizzesAt(
                        FramePresenter.LightBurstFrame(pipe.Posing.Timeline, null, null, tick, camera, pipe.Moments.Source, null), gate),
                };
            },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        seek.Frames.Bursts.Given = world;
        seek.Frames.CameraAt = CameraAt;
        seek.EntitiesOnly();
        seek.Frames.Follow(pass);
        seek.Show(604d);

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 204 ticks before 604").ShouldBe(1, "the control: from the checkpoint at 399");
        WhizzesFrom(seek, world, 604, 640).ShouldBe(played);
    }

    /// <summary>The camera-free pass's checkpoint at 665 of the blasts sounding <see cref="Impact"/>, nothing else dealt.</summary>
    private static SavedDeals ImpactsCheckpoint()
    {
        SoundPresenter pass = ImpactDeals();

        for (int tick = 100; tick <= 665; tick++)
        {
            pass.DealOnly(tick, BytesHeard.Value);
        }

        return pass.SaveDeck();
    }

    /// <summary>
    /// **A new demo forgets a checkpoint's deck the old one had yet to take** (review round 17, Sonnet, Fable): an
    /// approximate seek in the old demo adopts the checkpoint at 665 and a new demo opens before any sound past it is dealt.
    /// The new demo plays from 100 to 760 as though nothing were adopted, rather than taking the old checkpoint's deck at its
    /// first sound past 665. The new demo is another one, whose host fires only the old one's blasts past 665: the old
    /// demo's own would deal its checkpoint's deck by 665 whether taken or not. The control: the old checkpoint's deck is not
    /// the new demo's at 665, so a take would show.
    /// </summary>
    [Test]
    public void DemoOpen_SetWhileACheckpointDeckWaits_PlaysTheNewDemoAsIfNoneWere()
    {
        SavedDeals checkpoint = ImpactsCheckpoint();
        HostReads reopening = new([], [.. BytesHeard.Value.ShouldNotBeNull().Blasts.Where(static blast => blast.Tick > 665)]);
        reopening.Blasts.Count.ShouldBeGreaterThan(0, "the control: the new demo sounds past 665");

        Dictionary<int, string> Reopened(bool adopted)
        {
            SoundPresenter sound = SharedPresenter();
            Dictionary<int, string> decks = [];

            for (int tick = 450; tick <= 500; tick++)
            {
                PlayFrame(sound, tick, []);
            }

            if (adopted)
            {
                sound.AdoptCheckpointDeck(checkpoint, 665, demoCamera: true);
            }

            sound.DemoOpen = true;

            for (int tick = 100; tick <= 760; tick++)
            {
                PlayFrame(sound, tick, [], reopening);
                decks[tick] = sound.SaveDeck().Waves.Fingerprint();
            }

            return decks;
        }

        Dictionary<int, string> none = Reopened(adopted: false);

        checkpoint.Waves.Fingerprint().ShouldNotBe(none[665], "the control: taking the old deck would change the new demo's");
        Reopened(adopted: true).ShouldBe(none);
    }

    /// <summary>
    /// **A new demo forgets the old one's logged view deals** (review round 17, Fable): the old demo's viewmodel dealt
    /// <see cref="TiedScript"/> at 600, and the new demo adopts the camera-free checkpoint at 665 in place under another
    /// camera, which deals the view's own deals of the window again. The new demo's view dealt nothing, so its deck from 666
    /// is the one a viewer that never played the old demo lands with. The control: the old demo's view deal sits in that
    /// window, so a merge of it would show.
    /// </summary>
    [Test]
    public void DemoOpen_SetAfterAViewDeal_LeavesItOutOfTheNewDemosAdoption()
    {
        SavedDeals checkpoint = ImpactsCheckpoint();
        string before = string.Empty;
        string dealt = string.Empty;

        Dictionary<int, string> Adopted(bool viewDealtBefore)
        {
            SoundPresenter sound = SharedPresenter();
            Dictionary<int, string> decks = [];

            if (viewDealtBefore)
            {
                for (int tick = 450; tick <= 620; tick++)
                {
                    PlayFrame(sound, tick, tick == EventTick ? [PlaySoundOn(ViewmodelScene.ArmsEntityIndex, TiedScript)] : []);

                    if (tick == EventTick - 1)
                    {
                        before = sound.SaveDeck().Waves.Fingerprint();
                    }
                    else if (tick == EventTick)
                    {
                        dealt = sound.SaveDeck().Waves.Fingerprint();
                    }
                }

                sound.DemoOpen = true;
            }

            for (int tick = 100; tick <= 760; tick++)
            {
                if (tick == 666)
                {
                    sound.AdoptCheckpointDeck(checkpoint, 665);
                }

                PlayFrame(sound, tick, []);

                if (tick > 665)
                {
                    decks[tick] = sound.SaveDeck().Waves.Fingerprint();
                }
            }

            return decks;
        }

        Dictionary<int, string> fresh = Adopted(viewDealtBefore: false);
        Dictionary<int, string> reopened = Adopted(viewDealtBefore: true);

        (665 - EventTick).ShouldBeLessThan(SceneCheckpoints.SpacingTicks, "the old view deal is in the window");
        dealt.ShouldNotBe(before, "the control: the old demo's view dealt at 600, between the schedule's impacts");
        reopened.ShouldBe(fresh);
    }

    /// <summary>
    /// **A new demo forgets each player's foot and keeps the skip counter** (review round 18, all four seats): an approximate
    /// seek in the old demo put a checkpoint's feet back, player 3 on his left foot with a cached step. The setter forgets
    /// the side and the cache, `C_BasePlayer` members gone with the entities, and keeps `UpdateStepSound`'s static
    /// `iSkipStep`. The control: the adoption put the feet there.
    /// </summary>
    /// <param name="replaced">Whether a new demo opens after the adoption.</param>
    /// <param name="expected">The feet's fingerprint after.</param>
    [TestCase(false, "steps skip 5 sides 3=1 cache 3/1=step", TestName = "DemoOpen_KeptAfterAdoptedFeet_KeepsThem")]
    [TestCase(true, "steps skip 5 sides  cache ", TestName = "DemoOpen_SetAfterAdoptedFeet_ForgetsEachPlayersFootAndKeepsTheSkip")]
    public void DemoOpen_AfterAdoptedFeet_ForgetsOnlyThePlayers(bool replaced, string expected)
    {
        SavedDeals checkpoint = ImpactsCheckpoint() with
        {
            Feet = new SavedFootsteps(new Dictionary<int, int> { [3] = 1 }, new Dictionary<(int, int), (string, SceneSound)> { [(3, 1)] = ("step", ScriptWaveDeckConformanceTests.Dealt(FirstBlast, 0)) }, 5),
        };
        SoundPresenter sound = SharedPresenter();

        sound.AdoptCheckpointDeck(checkpoint, 665, demoCamera: true);

        if (replaced)
        {
            sound.DemoOpen = true;
        }

        sound.SaveDeck().Feet.Fingerprint().ShouldBe(expected);
    }

    /// <summary>
    /// **A new demo's whiz timer starts at zero** (review round 18, all four seats): `CBulletWhizTimer::LevelInitPreEntity`
    /// sets `m_nextWhizTime = 0` (clientsideeffects_test.cpp:192-195). An old demo's whiz left the wait set far ahead; a new
    /// demo hears its first near-miss whenever it comes. The control: kept, the old wait stands.
    /// </summary>
    /// <param name="replaced">Whether a new demo opens after the whiz.</param>
    /// <param name="nextSeconds">`m_nextWhizTime` after.</param>
    /// <param name="lastAsked">The run time last asked about, after.</param>
    [TestCase(false, 100d, 200d, TestName = "DemoOpen_KeptAfterAWhiz_KeepsItsWait")]
    [TestCase(true, 0d, 0d, TestName = "DemoOpen_SetAfterAWhiz_StartsTheWaitAtZero")]
    public void DemoOpen_AfterAWhiz_ResetsTheWaitOnlyForANewDemo(bool replaced, double nextSeconds, double lastAsked)
    {
        SoundPresenter sound = SharedPresenter();
        sound.Whizzes.Restore(new SavedWhiz(100d, 200d));

        if (replaced)
        {
            sound.DemoOpen = true;
        }

        sound.Whizzes.Save().ShouldBe(new SavedWhiz(nextSeconds, lastAsked));
    }
}
