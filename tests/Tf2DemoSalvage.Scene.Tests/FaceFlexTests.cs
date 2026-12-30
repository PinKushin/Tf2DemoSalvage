using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A player's face — <c>SetupGlobalWeights</c> as it runs for a TF player — on hand-built tables with known answers
/// (D38, B513).
/// </summary>
/// <remarks>
/// Two controllers — <c>smile</c> 0..1 and <c>lid</c> −1..1 — one rule copying <c>smile</c> into descriptor 0, and one
/// flex moving vertex 1 by (2, 0, 0) with a normal delta of (0, 0, 1).
/// </remarks>
public sealed class FaceFlexTests
{
    private static readonly StudioFlexData Model = new(
        ["smile"],
        [new("default", "smile", 0f, 1f), new("default", "lid", -1f, 1f)],
        [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f)])],
        [new StudioMeshFlex(0, 0, 0f, 1f, 10f, 11f, [new StudioVertAnim(1, 255, 0, (2f, 0f, 0f), (0f, 0f, 1f))])]);

    [Test]
    public void ActorFace_New_RestsEachControllerAtZeroInItsOwnRange()
    {
        // ResetFlexWeights: SetFlexWeight( i, 0 ) — normalised, so the −1..1 lid stores 0.5 and reads 0.
        ActorFace face = new(Model, "models/player/x.mdl", null);
        face.Step(0d, 1, [], []);

        face.FlexWeight(1).ShouldBe(0.5f);
        face.Global["smile"].ShouldBe(0f);
        face.Global["lid"].ShouldBe(0f);
    }

    [Test]
    public void Step_AnEventStartingNow_WaitsAFrame()
    {
        // EventThink tests the PREVIOUS frame's scene time: at 1.0 the last frame was 0.98, so it starts at 1.02.
        ActorFace face = new(Model, "m.mdl", null);
        SceneTaunt scene = Scene(Animation(1f, 4f, "smile"));

        face.Step(0.98d, 1, Playing(scene, 0.98d), []);
        face.Step(1.0d, 1, Playing(scene, 1.0d, thoughtFrom: 0.98d), []);
        face.Global["smile"].ShouldBe(0f);

        face.Step(1.02d, 1, Playing(scene, 1.02d, thoughtFrom: 1.0d), []);
        face.Global["smile"].ShouldBe(1f);
    }

    [Test]
    public void Step_AHalfWeightFlexAnimation_BlendsOverTheDecayedValue()
    {
        // Weight 0.5 toward 1: frame one 0 → 0.5; frame two decays first, 0.475, then 0.475 × 0.5 + 0.5 = 0.7375
        // (0.75 without the decay, c_baseflex.cpp:1703).
        ActorFace face = new(Model, "m.mdl", null);
        SceneTaunt scene = Scene(Animation(0f, 4f, "smile", 0.5f));

        face.Step(1d, 1, Playing(scene, 1d), []);
        face.Global["smile"].ShouldBe(0.5f, 1e-6f);

        face.Step(2d, 1, Playing(scene, 2d), []);
        face.Global["smile"].ShouldBe(0.7375f, 1e-6f);
    }

    [Test]
    public void Step_ASecondDrawerInOneFrame_DecaysAndBlendsAgain()
    {
        // A worn item calls the wearer's SetupGlobalWeights too (econ_entity.cpp:1377), and each call decays; the
        // same drawer twice in a frame is one call.
        ActorFace face = new(Model, "m.mdl", null);
        SceneTaunt scene = Scene(Animation(0f, 4f, "smile", 0.5f));

        face.Step(1d, 1, Playing(scene, 1d), []);
        face.Step(1d, 1, Playing(scene, 1d), []);
        face.Global["smile"].ShouldBe(0.5f, 1e-6f);

        face.Step(1d, 2, Playing(scene, 1d), []);
        face.Global["smile"].ShouldBe(0.7375f, 1e-6f);
    }

    [Test]
    public void Step_ATrackNamingAControllerTheModelLacks_WritesControllerZero()
    {
        // MAX( FindFlexController( name ), 0 ), c_baseflex.cpp:1987.
        ActorFace face = new(Model, "m.mdl", null);
        SceneTaunt scene = Scene(Animation(0f, 4f, "jaw_drop"));

        face.Step(0.5d, 1, Playing(scene, 0.5d), []);

        face.Global["smile"].ShouldBe(1f);
    }

    [Test]
    public void Step_TwoScenesAtOnce_BothReachTheFace()
    {
        ActorFace face = new(Model, "m.mdl", null);
        List<FaceScene> scenes =
        [
            .. Playing(Scene(Expression(0f, 4f, ("smile", 0.8f, 1f))), 2d),
            .. Playing(Scene(Expression(0f, 4f, ("lid", 0.25f, 1f))), 1d),
        ];

        face.Step(2d, 1, scenes, []);

        face.Global["smile"].ShouldBe(0.8f);
        face.Global["lid"].ShouldBe(0.25f);
    }

    [Test]
    public void Step_ASentenceBeingSpoken_AddsItsViseme()
    {
        // Phoneme 0 over the whole second, neutral emphasis: the normal class at amount 2 × 0.5 = 1, fully covering
        // the 0.08 s filter window, so the viseme's smile 0.6 is added once.
        FaceSources sources = new(Hearing([]), new Dictionary<string, Sentence>(), name => name == "phonemes" ? Phonemes() : null);
        ActorFace face = new(Model, "models/player/x.mdl", sources);
        Sentence sentence = new([new SentencePhoneme(0, 0f, 1f)], [], 22050, 22050);

        face.Step(0.5d, 1, [], [new FaceVoice(sentence, 0d, IgnorePhonemes: false)]);

        face.Global["smile"].ShouldBe(0.6f, 1e-6f);
    }

    /// <remarks>
    /// A line is as old as it has played, the sum of the frames' times, and the server's `curtime` is seconds to hours ahead of that; asked at
    /// `curtime` it is over before it starts (B1267). Half a second into a second's line on tick 0.
    /// </remarks>
    [TestCase(500d, 0.5d, 0.6f)]
    [TestCase(0.5d, 500d, 0f)]
    public void FaceDriving_AVoiceLine_IsAsOldAsTheClientHasRun(double curtime, double ran, float smile)
    {
        FaceSources sources = new(
            Hearing([Sound(0, "vo/line.wav", channel: 2, entity: 4)]),
            new Dictionary<string, Sentence>(StringComparer.OrdinalIgnoreCase)
            {
                ["sound\\vo\\line.wav"] = new([new SentencePhoneme(0, 0f, 1f)], [], 22050, 22050),
            },
            name => name == "phonemes" ? Phonemes() : null,
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { ["sound\\vo\\line.wav"] = 1f });
        EntityModelSet models = new() { Faces = sources, RunSeconds = ran };
        SceneProp player = new(
            4, "models/player/scout.mdl", SceneMath.Classify("models/player/scout.mdl"), new ScenePose { Scale = 1f }, null);

        models.Add([player], static _ => ModelFramesFixture.OneSecondLoop(string.Empty) with { Flex = Model });

        models.FaceDriving(player, curtime).ShouldNotBeNull()["smile"].ShouldBe(smile, 1e-6f);
    }

    [Test]
    public void Step_ASoundFlaggedIgnorePhonemes_MovesNoMouth()
    {
        FaceSources sources = new(Hearing([]), new Dictionary<string, Sentence>(), name => name == "phonemes" ? Phonemes() : null);
        ActorFace face = new(Model, "models/player/x.mdl", sources);
        Sentence sentence = new([new SentencePhoneme(0, 0f, 1f)], [], 22050, 22050);

        face.Step(0.5d, 1, [], [new FaceVoice(sentence, 0d, IgnorePhonemes: true)]);

        face.Global["smile"].ShouldBe(0f);
    }

    /// <summary>
    /// A delay of 0.1 s at 0.05 s a tick: an amount of 0.05 s is one tick, and `DelayTicksFor` adds the engine's whole extra
    /// tick, so two ticks of 0.05 s.
    /// </summary>
    private static readonly Core.Scene.InterpolationSchedule TenthOfASecond = Core.Scene.InterpolationSchedule.Constant(0.05d, 0.05d);

    /// <summary>
    /// A delay of 0.25 s until 1.0 s, then 0.1 s (B849): at 0.05 s a tick, a client of 0.05 / 1 / 20 under a minimum ratio of
    /// 4 is 4 / 20 = 0.2 s (five ticks), and from tick 20 under Valve's bounds 0.05 s (two ticks).
    /// </summary>
    private static Core.Scene.InterpolationSchedule FallingAtOneSecond()
    {
        Core.Net.ServerConVars raised = new();
        raised.Apply(new Core.Net.SetConVarMessage([new KeyValuePair<string, string>("sv_client_min_interp_ratio", "4")]));
        return Core.Scene.InterpolationSchedule.From(new Core.Net.ClientInterp(0.05f, 1f, 20f), raised, [(20, new Core.Net.ServerConVars())], 0.05d);
    }

    /// <summary>
    /// **A face reads the delay at its own time** (B849, B848 review 2, Fable): from 1.0 s the schedule is the same 0.1 s as
    /// <see cref="Step_FramesTooLongForTheHistory_Extrapolate"/>, so the same frames extrapolate to the same 0.975; read
    /// at the start of the recording, 0.25 s, the target stays inside the history and nothing extrapolates.
    /// </summary>
    [Test]
    public void Step_AfterTheDelayFell_UsesTheDelayAtItsTime()
    {
        SceneTaunt scene = Scene(Animation(0f, 4f, "smile", 0.5f));
        ActorFace face = new(Model, "m.mdl", null, interpolation: FallingAtOneSecond(), created: 1d);

        foreach (double t in (double[])[1.1d, 1.2d, 1.3d])
        {
            face.Step(t, 1, Playing(scene, t), []);
        }

        face.Global["smile"].ShouldBe(0.975f, 1e-5f);
    }

    /// <summary>
    /// **The frame that reads a fall still draws under the old delay** (B860): `FRAME_START` hands `m_iv_flexWeight` its
    /// amount before the frame's packets are read. The delay falls from 0.25 s to 0.1 s at tick 26, 1.3 s; frames at 1.1,
    /// 1.2 and 1.3 s. The frame at 1.3 started having read 1.2, so it draws as a face whose delay never fell; read at its
    /// own time it would extrapolate under 0.1 s to <see cref="Step_FramesTooLongForTheHistory_Extrapolate"/>'s 0.975.
    /// </summary>
    [Test]
    public void Step_TheFrameThatReadsAFall_DrawsUnderTheDelayItStartedWith()
    {
        Core.Net.ServerConVars raised = new();
        raised.Apply(new Core.Net.SetConVarMessage([new KeyValuePair<string, string>("sv_client_min_interp_ratio", "4")]));
        Core.Scene.InterpolationSchedule fallsAtTick26 = Core.Scene.InterpolationSchedule.From(
            new Core.Net.ClientInterp(0.05f, 1f, 20f), raised, [(26, new Core.Net.ServerConVars())], 0.05d);

        SceneTaunt scene = Scene(Animation(0f, 4f, "smile", 0.5f));
        ActorFace falling = new(Model, "m.mdl", null, interpolation: fallsAtTick26, created: 1d);
        ActorFace neverFell = new(Model, "m.mdl", null, interpolation: Core.Scene.InterpolationSchedule.Constant(0.05d, 0.2d), created: 1d);

        foreach (double t in (double[])[1.1d, 1.2d, 1.3d])
        {
            falling.Step(t, 1, Playing(scene, t), []);
            neverFell.Step(t, 1, Playing(scene, t), []);
        }

        falling.Global["smile"].ShouldBe(neverFell.Global["smile"], 1e-6f);
        System.Math.Abs(falling.Global["smile"] - 0.975f).ShouldBeGreaterThan(1e-3f, "read at its own time it extrapolates");
    }

    /// <summary>
    /// **The delay is the demo's tick's, on a server up for hours** (B1267): it falls from 0.25 s to 0.1 s at tick 1,000, 50 s in, and the face is drawn
    /// at ticks 20 to 26 while `curtime` stands at 501 to 501.3 s, which over 0.05 s is tick 10,020. So it draws as a face whose delay never fell.
    /// </summary>
    [Test]
    public void FaceDriving_OnAServerUpForHours_ReadsTheDelayAtTheDemosTick()
    {
        Core.Net.ServerConVars raised = new();
        raised.Apply(new Core.Net.SetConVarMessage([new KeyValuePair<string, string>("sv_client_min_interp_ratio", "4")]));
        SceneTaunt scene = Scene(Animation(0f, 4f, "smile", 0.5f));
        double at = 0d;
        FaceSources sources = new(
            new FaceFeed(_ => Playing(scene, at), static () => null, 0.05d)
            {
                Interpolation = Core.Scene.InterpolationSchedule.From(
                    new Core.Net.ClientInterp(0.05f, 1f, 20f), raised, [(1000, new Core.Net.ServerConVars())], 0.05d),
            },
            new Dictionary<string, Sentence>(),
            _ => null);
        EntityModelSet models = new() { Faces = sources };
        SceneProp player = new(
            4, "models/player/scout.mdl", SceneMath.Classify("models/player/scout.mdl"), new ScenePose { Scale = 1f }, null);
        models.Add([player], static _ => ModelFramesFixture.OneSecondLoop(string.Empty) with { Flex = Model });
        ActorFace neverFell = new(Model, "m.mdl", null, interpolation: Core.Scene.InterpolationSchedule.Constant(0.05d, 0.2d), created: 501d);
        ActorFace fell = new(Model, "m.mdl", null, interpolation: TenthOfASecond, created: 501d);
        float drawn = 0f;

        foreach (double t in (double[])[1d, 1.1d, 1.2d, 1.3d])
        {
            at = t;
            (models.RunSeconds, models.CurrentTick) = (t, t / 0.05d);
            drawn = models.FaceDriving(player, 500d + t).ShouldNotBeNull()["smile"];
            neverFell.Step(500d + t, 1, Playing(scene, t), []);
            fell.Step(500d + t, 1, Playing(scene, t), []);
        }

        drawn.ShouldBe(neverFell.Global["smile"], 1e-6f);
        System.Math.Abs(drawn - fell.Global["smile"]).ShouldBeGreaterThan(1e-3f, "the control: under the later delay it is another");
    }

    [Test]
    public void Step_WithTheLatchedHistory_StartsEachFrameFromWhatInterpolationLeft()
    {
        // Frames every 0.03 s from a reset at 1.0, interpolation 0.1 s, a half-weight track toward 1. Frames 1 and 2 match
        // the plain face (0.5, 0.7375): nothing has needed interpolating. Frame 2's latch stores 0.5 at 1.03 and arms it,
        // so frame 3 interpolates at 0.99 — before every latch but the reset's 0 at 1.0 — and the draw blends from 0:
        // 0.5, where the plain face gives 0.7375 × 0.95 × 0.5 + 0.5. The scene's own write never reached the history.
        SceneTaunt scene = Scene(Animation(0f, 4f, "smile", 0.5f));
        ActorFace latched = new(Model, "m.mdl", null, interpolation: TenthOfASecond, created: 1d);
        ActorFace plain = new(Model, "m.mdl", null);

        // Inside the ramp's interior samples, where it is exactly 0.5.
        foreach (double t in (double[])[1.03d, 1.06d, 1.09d])
        {
            latched.Step(t, 1, Playing(scene, t), []);
            plain.Step(t, 1, Playing(scene, t), []);
        }

        latched.Global["smile"].ShouldBe(0.5f, 1e-5f);
        plain.Global["smile"].ShouldBe((float)((0.7375f * 0.95d * 0.5d) + 0.5d), 1e-5f);
    }

    [Test]
    public void Step_FramesTooLongForTheHistory_Extrapolate()
    {
        // At 0.1 s a frame, frame 3 asks for 1.2 while the newest latch is 1.1 (0.5) after 1.0 (0): _Extrapolate takes
        // Lerp( 1 + 0.1 / 0.1, 0, 0.5 ) = 1, and the draw blends from there: 1 × 0.95 × 0.5 + 0.5.
        SceneTaunt scene = Scene(Animation(0f, 4f, "smile", 0.5f));
        ActorFace face = new(Model, "m.mdl", null, interpolation: TenthOfASecond, created: 1d);

        foreach (double t in (double[])[1.1d, 1.2d, 1.3d])
        {
            face.Step(t, 1, Playing(scene, t), []);
        }

        face.Global["smile"].ShouldBe(0.975f, 1e-5f);
    }

    [Test]
    public void Voices_ASentenceOnAnyChannel_FeedsTheMouth()
    {
        // MIX_MixChannelsToPaintbuffer (engine.dll 0x18003f7f0): a sentence qualifies on any channel, CHAN_STATIC too.
        FaceSources sources = Sources([Sound(0, "player/taunt_burp.wav", channel: 6)]);

        sources.Voices(1, 0.5d).ShouldHaveSingleItem().StartedSeconds.ShouldBe(0d);
    }

    [Test]
    public void Voices_AVoiceLineWithoutASentenceEnding_ClearsTheMouth()
    {
        // S_FreeChannel (0x1800449d0): a CHAN_VOICE channel whose source is not in the mouth empties it.
        FaceSources sources = Sources(
        [
            Sound(0, "player/taunt_burp.wav", channel: 6),
            Sound(10, "vo/silent.wav", channel: 2),
        ]);

        sources.Voices(1, 0.2d).Count.ShouldBe(1, "the line is playing; nothing has ended");
        sources.Voices(1, 0.4d).ShouldBeEmpty("the silent line ended at 0.15 + 0.1 and cleared the burp");
    }

    [Test]
    public void Voices_AnOrdinaryChannelEnding_LeavesTheMouth()
    {
        FaceSources sources = Sources(
        [
            Sound(0, "player/taunt_burp.wav", channel: 6),
            Sound(10, "vo/silent.wav", channel: 1),
        ]);

        sources.Voices(1, 0.4d).Count.ShouldBe(1);
    }

    [Test]
    public void Voices_ThePitch_ScalesTheElapsedTime()
    {
        FaceSources sources = Sources([Sound(0, "player/taunt_burp.wav", channel: 6, pitch: 200)]);

        sources.Voices(1, 0.25d).ShouldHaveSingleItem().Rate.ShouldBe(2d);
        sources.Voices(1, 0.6d).ShouldBeEmpty("a one-second sound at double pitch ends at half a second");
    }

    [Test]
    public void Voices_ASoundNamingASpeaker_MovesTheSpeakersMouth()
    {
        // The mouth update reads the channel's speaker entity first (engine.dll 0x180046cf0): entity 50's sound with
        // speaker 1 moves 1's mouth and not its own; a stop from 50 (which carries no speaker) still frees it.
        FaceSources sources = Sources(
        [
            Sound(0, "player/taunt_burp.wav", channel: 6, entity: 50) with { SpeakerEntity = 1 },
            Sound(20, "player/taunt_burp.wav", channel: 6, entity: 50) with { IsStop = true },
        ]);

        sources.Voices(1, 0.1d).ShouldHaveSingleItem();
        sources.Voices(50, 0.1d).ShouldBeEmpty();
        sources.Voices(1, 0.4d).ShouldBeEmpty("the stop at 0.3 freed the speaker's channel");
    }

    [Test]
    public void Voices_ASoundTheCacheDoesNotCount_EndsAtItsFilesLength()
    {
        // vo/uncounted.wav is in no cache; its file says 0.1 s, so on CHAN_VOICE it ends at 0.25 and empties the mouth.
        FaceSources sources = new(
            Hearing([Sound(0, "player/taunt_burp.wav", channel: 6), Sound(10, "vo/uncounted.wav", channel: 2)]),
            new Dictionary<string, Sentence>(StringComparer.OrdinalIgnoreCase)
            {
                ["sound\\player\\taunt_burp.wav"] = new([new SentencePhoneme(0, 0f, 1f)], [], 22050, 22050),
            },
            _ => null,
            new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { ["sound\\player\\taunt_burp.wav"] = 1f },
            path => path.EndsWith("uncounted.wav", StringComparison.OrdinalIgnoreCase) ? 0.1f : null);

        sources.Voices(1, 0.2d).Count.ShouldBe(1);
        sources.Voices(1, 0.3d).ShouldBeEmpty();
    }

    /// <summary>A demo that plays no scene and has read <paramref name="sounds"/>.</summary>
    private static FaceFeed Hearing(List<SceneSound> sounds) => new(_ => [], () => (sounds, ClientClock.None), 0.015);

    /// <summary>One scene playing, its clock at <paramref name="now"/>.</summary>
    /// <param name="plan">The scene.</param>
    /// <param name="now">Its time.</param>
    /// <param name="thoughtFrom">The time this frame's think tested its events at; <paramref name="now"/> by default.</param>
    private static List<FaceScene> Playing(SceneTaunt plan, double now, double? thoughtFrom = null) =>
        [new(plan, (float)now, (float)(thoughtFrom ?? now))];

    private static FaceSources Sources(List<SceneSound> sounds) =>
        new(Hearing(sounds), new Dictionary<string, Sentence>(StringComparer.OrdinalIgnoreCase)
        {
            ["sound\\player\\taunt_burp.wav"] = new([new SentencePhoneme(0, 0f, 1f)], [], 22050, 22050),
        },
        _ => null,
        new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            ["sound\\player\\taunt_burp.wav"] = 1f,
            ["sound\\vo\\silent.wav"] = 0.1f,
        });

    private static SceneSound Sound(int tick, string name, int channel, int pitch = 100, int entity = 1) =>
        new(tick, name, 0, entity, channel, 1f, 75, pitch, 0f, 0f, 0f, 0f);

    [Test]
    public void Delay_TheFirstFrame_BlendsNothing()
    {
        float[] delayed = [0f];
        double time = 0d;

        FaceFlex.Delay([1f], delayed, ref time, 1d, 0.033d);

        delayed[0].ShouldBe(0f);
        time.ShouldBe(1d);
    }

    [Test]
    public void Delay_OneFrameOf33Milliseconds_MovesAFifthOfTheWay()
    {
        // ExponentialDecay( 0.8, 0.033, 0.033 ) = 0.8: delayed = 0 × 0.8 + 1 × 0.2.
        float[] delayed = [0f];
        double time = 1d;

        FaceFlex.Delay([1f], delayed, ref time, 1.033d, 0.033d);

        delayed[0].ShouldBe(0.2f, 1e-5f);
    }

    [Test]
    public void Local_AControllerTheActorNeverSet_ReadsZero() =>
        FaceFlex.Local(Model, new Dictionary<string, float> { ["smile"] = 0.3f }).ShouldBe([0.3f, 0f]);

    [Test]
    public void Deltas_ASmile_MovesItsVertexByTheWeight()
    {
        (float[] positions, float[] normals) = FaceFlex.Deltas(Model, [0.5f], [0.5f], vertexCount: 2).ShouldNotBeNull();

        positions.ShouldBe([0f, 0f, 0f, 1f, 0f, 0f]);
        normals.ShouldBe([0f, 0f, 0f, 0f, 0f, 0.5f]);
    }

    /// <remarks>
    /// The arrays are reused across faces and frames (finding 80), so a call must start from zero: a 0.5 smile after a
    /// 1.0 one is the 0.5 smile, not their sum. The dirty first call is what tells cleared from fresh.
    /// </remarks>
    [Test]
    public void Deltas_IntoReusedArrays_StartsFromZeroAndReturnsThem()
    {
        float[] positions = new float[6];
        float[] normals = new float[6];

        _ = FaceFlex.Deltas(Model, [1f], [1f], positions, normals);
        (float[] moved, float[] turned) = FaceFlex.Deltas(Model, [0.5f], [0.5f], positions, normals).ShouldNotBeNull();

        moved.ShouldBeSameAs(positions);
        moved.ShouldBe([0f, 0f, 0f, 1f, 0f, 0f]);
        turned.ShouldBe([0f, 0f, 0f, 0f, 0f, 0.5f]);
    }

    /// <remarks>A reused stream must lose what an earlier face wrote where this one writes nothing (a corner out of range).</remarks>
    [Test]
    public void InBufferOrder_IntoADirtyStream_ClearsWhatItDoesNotWrite()
    {
        float[] stream = [9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f];

        float[] written = FaceFlex.InBufferOrder(([1f, 2f, 3f], [4f, 5f, 6f]), [0], [0, 7], stream);

        written.ShouldBeSameAs(stream);
        written.ShouldBe([1f, 2f, 3f, 4f, 5f, 6f, 0f, 0f, 0f, 0f, 0f, 0f]);
    }

    [Test]
    public void Deltas_NoWeight_IsNull() => FaceFlex.Deltas(Model, [0f], [0f], vertexCount: 2).ShouldBeNull();

    [Test]
    public void InBufferOrder_EachBufferVertex_TakesItsCornersVertexsDeltas()
    {
        // Corners 0, 1, 2 are .vvd vertices 1, 0, 1; the buffer holds corners 2, 0, 1.
        float[] stream = FaceFlex.InBufferOrder(([0f, 0f, 0f, 1f, 2f, 3f], [0f, 0f, 0f, 4f, 5f, 6f]), [1, 0, 1], [2, 0, 1]);

        stream.ShouldBe([1f, 2f, 3f, 4f, 5f, 6f, 1f, 2f, 3f, 4f, 5f, 6f, 0f, 0f, 0f, 0f, 0f, 0f]);
    }

    /// <remarks>
    /// The list is the buffer vertices whose <c>.vvd</c> vertex any of the model's flexes moves (finding 92). The model's
    /// one flex moves vertex 1, which corners 0 and 2 carry, at buffer slots 1 and 0.
    /// </remarks>
    [Test]
    public void FlexedCorners_AModelWhoseFlexMovesOneVertex_ListsOnlyTheBufferSlotsCarryingIt()
    {
        FlexedCorners map = FaceFlex.FlexedCorners(Model, [1, 0, 1], [2, 0, 1]);

        map.At.ShouldBe([0, 1]);
        map.From.ShouldBe([3, 3]);
    }

    /// <remarks>
    /// The decision under test: a slot no flex can move is never walked. Its sentinel survives, which a full walk would
    /// have overwritten with zero; and every slot it does write matches the full walk's value.
    /// </remarks>
    [Test]
    public void IntoFlexedSlots_AStreamWithAnUnflexedSlot_WritesTheFullWalksValuesAndLeavesTheRestUntouched()
    {
        (float[], float[]) deltas = ([0f, 0f, 0f, 1f, 2f, 3f], [0f, 0f, 0f, 4f, 5f, 6f]);
        float[] full = FaceFlex.InBufferOrder(deltas, [1, 0, 1], [2, 0, 1]);
        float[] stream = new float[18];
        stream.AsSpan(12).Fill(9f);

        float[] written = FaceFlex.IntoFlexedSlots(deltas, FaceFlex.FlexedCorners(Model, [1, 0, 1], [2, 0, 1]), stream);

        written.ShouldBeSameAs(stream);
        written.ShouldBe([1f, 2f, 3f, 4f, 5f, 6f, 1f, 2f, 3f, 4f, 5f, 6f, 9f, 9f, 9f, 9f, 9f, 9f]);
        written[..12].ShouldBe(full[..12]);
    }

    private static SceneTaunt Scene(SceneExpression expression) =>
        new() { Expressions = [expression], Duration = 5f };

    private static SceneTaunt Scene(SceneFlexAnimation animation) =>
        new() { FlexAnimations = [animation], Duration = 5f };

    /// <summary>A flex animation holding one controller at 1 throughout.</summary>
    private static SceneFlexAnimation Animation(float start, float end, string controller, float? ramp = null) =>
        new(start, end, ramp is { } r ? [new(0f, r), new(1f, r), new(2f, r), new(3f, r), new(4f, r)] : [], [new SceneFlexTrack(controller, true, false, 0f, 1f,
            [new SceneFlexSample(0f, 1f, 0), new SceneFlexSample((end - start) / 2f, 1f, 0), new SceneFlexSample(end - start, 1f, 0)],
            [])]);

    private static SceneExpression Expression(float start, float end, params (string Name, float Weight, float Influence)[] weights) =>
        new(start, end, [], Array.ConvertAll(weights, w => new SceneExpressionWeight(w.Name, w.Weight, w.Influence)));

    /// <summary>A phoneme file: one setting, smile 0.6, at phoneme code 0 through the index table.</summary>
    private static FlexSettings Phonemes()
    {
        byte[] file = new byte[1024];
        Span<byte> s = file;
        Encoding.ASCII.GetBytes("aa\0smile\0").CopyTo(s[500..]);

        Int(s, 76, 1);
        Int(s, 80, 200);
        Int(s, 88, 1);
        Int(s, 92, 600);
        Int(s, 600, 0);
        Int(s, 96, 1);
        Int(s, 100, 400);
        Int(s, 400, 503);
        Int(s, 200, 500 - 200);
        Int(s, 208, 1);
        Int(s, 220, 300 - 200);
        Int(s, 300, 0);
        BinaryPrimitives.WriteSingleLittleEndian(s[304..], 0.6f);
        BinaryPrimitives.WriteSingleLittleEndian(s[308..], 1f);

        return FlexSettings.Read(file);
    }

    private static void Int(Span<byte> s, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(s[at..], value);
}

/// <summary>A face stepped where the three clocks begin as one, at 0.05 s a tick.</summary>
internal static class FaceTestClock
{
    /// <remarks>A millionth of a tick more, so that a whole tick the division leaves a hair short is not the one before.</remarks>
    internal static void Step(this ActorFace face, double t, int caller, IReadOnlyList<FaceScene> scenes, IReadOnlyList<FaceVoice> voices) =>
        face.Step(new FaceClock(t, t, (t / 0.05d) + 1e-6d), caller, scenes, voices);
}
