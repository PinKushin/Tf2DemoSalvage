using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// B876 session 5h, item 4: a client-side-animated entity's pose parameters are latched every frame
/// (`UpdateClientSideAnimation`, `c_baseanimating.cpp:5134-5146`) and interpolated over that history
/// (`InterpolateServerEntities`, `cdll_client_int.cpp:2156`), so a wire change echoes through the spline.
/// </summary>
/// <remarks>
/// **The fixture, by hand** (*arithmetic*): settled at 0.2, frames every 0.04 s, interpolation 0.1 s, the wire writes 0.8
/// before the 1.00 frame. `m_iv_flPoseParameter` splines — `AddVar( m_flPoseParameter, &amp;m_iv_flPoseParameter,
/// LATCH_ANIMATION_VAR, true )` (`c_baseanimating.cpp:890`) carries no `INTERPOLATE_LINEAR_ONLY`, so a third sample more than
/// `0.0001f` older sets `m_bHermite` (`interpolatedvar.h:851-859`). 1.00: not armed, draws 0.8 and latches (0.96, 0.8).
/// 1.04: target 0.94 between (0.92, 0.2) and (0.96, 0.8), third sample 0.2, frac 0.5: `Hermite_Spline` 0.425, latched at
/// 1.00. 1.08: target 0.98 over 0.2, 0.8, 0.425: 0.734375. 1.12: target 1.02 over 0.8, 0.425, 0.734375: 0.494140625.
/// </remarks>
public sealed class PoseLatchConformanceTests
{
    private const double Lerp = 0.1d;

    [Test]
    public void InterpolateAndLatch_AWireChangeAfterASettledValue_EchoesThroughTheSpline()
    {
        float[] live = [0.2f];
        FrameLatchedArray latch = new(live, Frame(15));
        List<float> drawn = [];

        for (int frame = 15; frame <= 28; frame++)
        {
            if (frame == 25)
            {
                live[0] = 0.8f;
            }

            latch.InterpolateAndLatch(Frame(frame), Lerp, live, []);

            if (frame >= 25)
            {
                drawn.Add(live[0]);
            }
        }

        drawn[0].ShouldBe(0.8f);
        drawn[1].ShouldBe(0.425f, 1e-6f);
        drawn[2].ShouldBe(0.734375f, 1e-6f);
        drawn[3].ShouldBe(0.494140625f, 1e-6f);
    }

    /// <remarks>
    /// Through the scene, at the engine's amount: `GetInterpolationAmount` is `TICK_INTERVAL * ( TIME_TO_TICKS(
    /// GetClientInterpAmount() ) + 1 )` (<see cref="ScenePropTrack.DelayTicksFor"/>), so at a 1/40 s tick 0.1 s is 0.125 s.
    /// 1.00 draws 0.8, latched at 0.96. 1.04: target 0.915, between (0.88, 0.2) and (0.92, 0.2): 0.2 — armed, so the
    /// interpolation overwrites the wire's 0.8 — latched at 1.00. 1.08: target 0.955 between (0.92, 0.2) and (0.96, 0.8),
    /// frac 0.875, third sample 0.2: 0.716796875. 1.12: target 0.995 between (0.96, 0.8) and (1.00, 0.2), frac 0.875, third
    /// sample 0.2: 0.29140625 (*arithmetic*).
    /// </remarks>
    [Test]
    public void LatchAnimationVariables_AClientSideProp_DrawsTheEcho()
    {
        List<float> drawn = Run(clientSide: true);

        drawn.ShouldBe([0.8f, 0.2f, 0.716796875f, 0.29140625f], tolerance: 1e-6f);
    }

    /// <remarks>
    /// B876 session 5i, item 3: `m_iv_flEncodedController` takes the same latch (`c_baseanimating.cpp:889`,
    /// `LATCH_ANIMATION_VAR`, no `INTERPOLATE_LINEAR_ONLY`), so the same fixture draws the same echo.
    /// </remarks>
    [Test]
    public void LatchAnimationVariables_AClientSidePropsBoneController_DrawsTheEcho()
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [];
        List<float> drawn = [];

        for (int frame = 15; frame <= 28; frame++)
        {
            SceneProp prop = Prop(0.5f);
            props.Clear();
            props.Add(prop with { Pose = prop.Pose with { BoneControllers = [frame >= 25 ? 0.8f : 0.2f] } });
            models.LatchAnimationVariables(props, Frame(frame));

            if (frame >= 25)
            {
                drawn.Add(props[0].Pose.BoneControllers[0]);
                props[0].Pose.PoseParameters[0].ShouldBe(0.5f, "the pose parameters did not move");
            }
        }

        drawn.ShouldBe([0.8f, 0.2f, 0.716796875f, 0.29140625f], tolerance: 1e-6f);
    }

    [Test]
    public void LatchAnimationVariables_AServerAnimatedProp_DrawsTheWire()
    {
        // The control: `m_bClientSideAnimation` false, so `UpdateClientSideAnimation` latches nothing (`:5137`).
        Run(clientSide: false).ShouldBe([0.8f, 0.8f, 0.8f, 0.8f]);
    }

    [Test]
    public void LatchAnimationVariables_ASettledThenChangedProp_IsListedOnlyWhileTheHistoryMoves()
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [Prop(0.2f)];

        for (int frame = 15; frame <= 24; frame++)
        {
            models.LatchAnimationVariables(props, Frame(frame));
        }

        models.PoseParametersListed(7).ShouldBeFalse("settled: the interpolation answered noMoreChanges");

        props[0] = Prop(0.8f);
        models.LatchAnimationVariables(props, Frame(25));
        models.PoseParametersListed(7).ShouldBeTrue("the latched value differs from the head (interpolatedvar.h:636-638)");
    }

    [Test]
    public void LatchAnimationVariables_ASeekBack_StartsFromTheWire()
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [Prop(0.2f)];

        for (int frame = 15; frame <= 27; frame++)
        {
            props[0] = Prop(frame >= 25 ? 0.8f : 0.2f);
            models.LatchAnimationVariables(props, Frame(frame));
        }

        props[0].Pose.PoseParameters[0].ShouldBe(0.716796875f, 1e-6f, "the control: mid-echo");

        props[0] = Prop(0.8f);
        models.LatchAnimationVariables(props, Frame(20));
        props[0].Pose.PoseParameters[0].ShouldBe(0.8f);
    }

    /// <remarks>
    /// **A seek replays the per-frame latch over the frames a backwards skip renders** (B876 session 5m, (b), settled by the
    /// lead; `UpdateClientSideAnimation`, `c_baseanimating.cpp:5134-5146`, latches after `InterpolateServerEntities`).
    /// Skip frames at 1.0, 2.5 and 4.0 s stating 0.2, 0.8 and <paramref name="third"/>, then the seek's frame at 5.5 stating
    /// 0.5. 1.0 seeds 0.2. 2.5: the wire writes 0.8, nothing is armed, the latch arms. 4.0: the wire writes 0.5, but the
    /// armed variable's target (3.875) is past its newest entry, so the interpolation writes 0.8 over it and disarms; the
    /// latch reads 0.8. 5.5: the wire is unchanged, nothing writes: 0.8 — the second change is never drawn. The control
    /// states 0.8 at 4.0 (no second change in the next loop): 5.5's wire change to 0.5 is drawn on time. Starting from the
    /// wire draws 0.5 for both.
    /// </remarks>
    [TestCase(0.5f, 0.8f)]
    [TestCase(0.8f, 0.5f)]
    public void LatchAnimationVariables_ASeekPastChangesInConsecutiveSkipLoops_NeverDrawsTheSecond(float third, float drawn)
    {
        EntityModelSet models = Models();
        models.SkipLatchFrames = entity => entity == 7
            ? [new(1.0d, Prop(0.2f).Pose, null), new(2.5d, Prop(0.8f).Pose, null), new(4.0d, Prop(third).Pose, null)]
            : [];
        List<SceneProp> props = [Prop(0.5f)];

        models.LatchAnimationVariables(props, 5.5d);

        props[0].Pose.PoseParameters[0].ShouldBe(drawn);
    }

    /// <remarks>
    /// **The controllers and the overlay take the same replay** (B876 session 5m, item 5): `m_iv_flEncodedController` and
    /// `m_iv_AnimOverlay` are `LATCH_ANIMATION_VAR` too (`c_baseanimating.cpp:889`, `:878`), latched by the same
    /// `UpdateClientSideAnimation`. The pose fixture above, with the value in the one controller and the one overlay's weight:
    /// 0.2, 0.8, <paramref name="third"/> at the skip frames, 0.5 at the seek's — 0.8 when the second change fell in the next
    /// loop, the wire's 0.5 otherwise.
    /// </remarks>
    [TestCase(0.5f, 0.8f)]
    [TestCase(0.8f, 0.5f)]
    public void LatchAnimationVariables_ASeekPastControllerAndOverlayChangesInConsecutiveSkipLoops_NeverDrawsTheSecond(float third, float drawn)
    {
        EntityModelSet models = Models();
        models.SkipLatchFrames = entity => entity == 7
            ? [new(1.0d, Animated(0.2f).Pose, null), new(2.5d, Animated(0.8f).Pose, null), new(4.0d, Animated(third).Pose, null)]
            : [];
        List<SceneProp> props = [Animated(0.5f)];

        models.LatchAnimationVariables(props, 5.5d);

        props[0].Pose.BoneControllers[0].ShouldBe(drawn);
        props[0].Pose.Layers[0].Weight.ShouldBe(drawn);
    }

    /// <remarks>
    /// **Each skip frame latches as the model it held then** (B876 session 5m, item 4): a `CDynamicProp` latches only while its
    /// sequence has a cycle rate (`C_DynamicProp::ComputeClientSideAnimationFlags`, `c_props.cpp:104-117`), which is its
    /// model's. The fixture above with sequence 0 throughout; the frame at 2.5 held a model whose sequence 0 is still, so it
    /// did not latch and dropped the history, and 4.0 restarts from its wire's 0.5 — the seek's frame draws 0.5. The same
    /// frames under the seek moment's model draw 0.8.
    /// </remarks>
    [TestCase("models/still.mdl", 0.5f)]
    [TestCase(null, 0.8f)]
    public void LatchAnimationVariables_ASkipFrameUnderAnEarlierModel_LatchesAsThatModelDid(string? earlier, float drawn)
    {
        EntityModelSet models = Models();
        SceneProp Dynamic(float pose) => Prop(pose) with { ClassName = "CDynamicProp" };

        models.Add([Dynamic(0.2f), Dynamic(0.2f) with { ModelPath = "models/still.mdl" }], path => path == "models/still.mdl"
            ? StillFirst(path)
            : ModelFramesFixture.LoopAndStill(path));
        models.SkipLatchFrames = entity =>
            [new(1.0d, Dynamic(0.2f).Pose, null), new(2.5d, Dynamic(0.8f).Pose, earlier), new(4.0d, Dynamic(0.5f).Pose, null)];
        List<SceneProp> props = [Dynamic(0.5f)];

        models.LatchAnimationVariables(props, 5.5d);

        props[0].Pose.PoseParameters[0].ShouldBe(drawn);
    }

    /// <remarks>
    /// **A forward skip reads on from where playback is** (B876 session 5m, item 3): `SkipToTick` reloads only for a target
    /// behind the current tick (engine.dll `0x180074e10`, session 5c Part A), and this viewer draws each forward read loop,
    /// so those frames continue the histories across the 99-command gaps — the consecutive-loop fixture above, played frame by
    /// frame: 1.0, 2.5, 4.0 each reading on, then 5.5 draws 0.8, and no replay from the file's start is asked for. A caller
    /// that does not say where its frames read from reseeds at each gap past a second (0.5); a reload at 5.5 replays.
    /// </remarks>
    [TestCase(4d, 0.8f, 0)]
    [TestCase(null, 0.5f, 1)]
    [TestCase(double.NegativeInfinity, 0.5f, 1)]
    public void LatchAnimationVariables_AForwardSkipsReadLoops_ContinueTheHistoriesWithoutAReplay(double? readFrom, float drawn, int replays)
    {
        EntityModelSet models = Models();
        int asked = 0;
        models.SkipLatchFrames = _ =>
        {
            asked++;
            return [];
        };
        List<SceneProp> props = [];

        foreach ((double seconds, float pose, double from) in new[] { (1.0d, 0.2f, double.NegativeInfinity), (2.5d, 0.8f, 1d), (4.0d, 0.5f, 2.5d) })
        {
            models.FrameReadFrom = from;
            props.Clear();
            props.Add(Prop(pose));
            models.LatchAnimationVariables(props, seconds);
        }

        models.FrameReadFrom = readFrom;
        props.Clear();
        props.Add(Prop(0.5f));
        models.LatchAnimationVariables(props, 5.5d);

        props[0].Pose.PoseParameters[0].ShouldBe(drawn);
        asked.ShouldBe(1 + replays, "the first frame is a reload; only a reload or a seek asks for the skip frames");
    }

    /// <remarks>
    /// **The output: a seek into a recording draws what its skip frames latched** (B876 session 5m, (b)). A client-side prop
    /// stating every tick 100-400, pose parameter 0.2, then 0.8 from 220 and 0.5 from 300; a backwards skip to 400 renders
    /// 196, 295 and 394 (skip curtimes 188, 288, 388 ticks), which read 0.2, 0.8 and 0.5 — two consecutive loops' changes —
    /// so 394's latch reads 0.8 and 400, whose wire is unchanged, draws 0.8. The control is the scene with no recording to
    /// replay, which starts from the wire's 0.5.
    /// </remarks>
    [TestCase(true, 0.8f)]
    [TestCase(false, 0.5f)]
    public void LatchAnimationVariables_ASeekIntoARecording_DrawsWhatItsSkipFramesLatched(bool replays, float drawn)
    {
        int[] ticks = [.. System.Linq.Enumerable.Range(100, 301)];
        DemoTimeline timeline = DemoTimeline.Build(Core.Tests.SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. System.Linq.Enumerable.Select(ticks, _ => (bool?)true)],
            [.. System.Linq.Enumerable.Select(ticks, _ => (float?)1f)],
            [.. System.Linq.Enumerable.Select(ticks, _ => (bool?)false)],
            [.. System.Linq.Enumerable.Select(ticks, _ => (int?)0)],
            [.. System.Linq.Enumerable.Select(ticks, tick => (tick, 1, new[] { tick switch { >= 300 => 0.5f, >= 220 => 0.8f, _ => 0.2f } }, (float?)null, (int?)null))]));
        EntityModelSet models = new() { IntervalPerTick = timeline.IntervalPerTick };
        List<SceneProp> props = [];

        if (replays)
        {
            models.SkipLatchFrames = entity => timeline.SkipLatchFrames(entity, 400);
        }

        timeline.PropsAt(400, props);
        props.ShouldHaveSingleItem().Pose.PoseParameters[0].ShouldBe(0.5f, "the instrument: the wire states 0.5 at 400");
        models.LatchAnimationVariables(props, timeline.Clock.CurTickAt(400) * timeline.IntervalPerTick);

        props[0].Pose.PoseParameters[0].ShouldBe(drawn);
    }

    /// <remarks>
    /// **A player's pose parameters, B876 session 5j** (*arithmetic*, the scene fixture above): the anim state writes
    /// `body_pitch` (normalised over 0..1, so the eye pitch −0.8 is 0.8) after the frame-start interpolation and before the
    /// latch (`c_tf_player.cpp:4275-4303`). Alive, it writes every frame, so 0.8 is drawn throughout. Control-stunned from
    /// 1.04, it writes nothing (`tf_playeranimstate.cpp`, `if ( !bIsImmobilized || bInTaunt || bInKart )`), so the
    /// interpolation's echo is drawn: 0.8, 0.2, 0.716796875, 0.29140625, the prop's numbers.
    /// </remarks>
    [TestCase(true, new[] { 0.8f, 0.8f, 0.8f, 0.8f })]
    [TestCase(false, new[] { 0.8f, 0.2f, 0.716796875f, 0.29140625f })]
    public void LatchAnimationVariables_APlayersAimAfterAStun_EchoesOnlyWhereTheAnimStateSkips(bool writes, float[] expected)
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [];
        List<float> drawn = [];

        models.Add(
            [Player(0f, true)],
            path => WithBodyPitch(ModelFramesFixture.OneSecondLoop(path)));

        for (int frame = 15; frame <= 28; frame++)
        {
            props.Clear();
            props.Add(Player(frame >= 25 ? -0.8f : -0.2f, writes || frame <= 25));
            models.LatchAnimationVariables(props, Frame(frame));

            // Untouched, the model draws the anim state's value: `body_pitch` is −eye pitch over 0..1.
            ScenePose pose = props[0].Pose;
            drawn.Add(pose.PoseParameters.Count == 0 ? -pose.EyePitch!.Value : pose.PoseParameters[0]);
        }

        drawn.GetRange(10, 4).ShouldBe(expected, tolerance: 1e-6f);
    }

    /// <remarks>
    /// **`C_DynamicProp`'s list flags** (B876 session 5j): `ComputeClientSideAnimationFlags` (`c_props.cpp:104-117`) is 0 for a
    /// sequence whose `GetSequenceCycleRate` is 0, so `UpdateClientSideAnimations` skips the entity and nothing latches: the
    /// wire's 0.8 is drawn. The classes that take the override on the wire are `CDynamicProp`, `CBasePropDoor` (`:121`) and
    /// `CPropVehicleChoreoGeneric`. The controls: the looping sequence (rate 1) latches and echoes; a class without the
    /// override latches on the still sequence too.
    /// </remarks>
    [TestCase("CDynamicProp", 1, false)]
    [TestCase("CBasePropDoor", 1, false)]
    [TestCase("CPropVehicleChoreoGeneric", 1, false)]
    [TestCase("CDynamicProp", 0, true)]
    [TestCase("CPhysicsProp", 1, true)]
    public void LatchAnimationVariables_ADynamicPropsStillSequence_LatchesNothing(string className, int sequence, bool echoes)
    {
        float[] echo = [0.8f, 0.2f, 0.716796875f, 0.29140625f];

        RunDynamic(className, frame => sequence).ShouldBe(echoes ? echo : [0.8f, 0.8f, 0.8f, 0.8f], tolerance: 1e-6f);
    }

    /// <remarks>
    /// **Recomputed when the wire changes the sequence** (`PostDataUpdate`, `c_baseanimating.cpp:4721-4734`): echoing on the
    /// loop, a switch to the still sequence at 1.08 drops the entity from the list, so 1.08 and 1.12 draw the wire.
    /// </remarks>
    [Test]
    public void LatchAnimationVariables_ADynamicPropSwitchedToAStillSequence_StopsLatching()
    {
        RunDynamic("CDynamicProp", frame => frame >= 27 ? 1 : 0).ShouldBe([0.8f, 0.2f, 0.8f, 0.8f], tolerance: 1e-6f);
    }

    private static List<float> RunDynamic(string className, System.Func<int, int> sequenceAt)
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [];
        List<float> drawn = [];

        models.Add([Prop(0.2f)], ModelFramesFixture.LoopAndStill);

        for (int frame = 15; frame <= 28; frame++)
        {
            SceneProp prop = Prop(frame >= 25 ? 0.8f : 0.2f);
            props.Clear();
            props.Add(prop with { ClassName = className, Pose = prop.Pose with { Sequence = sequenceAt(frame) } });
            models.LatchAnimationVariables(props, Frame(frame));

            if (frame >= 25)
            {
                drawn.Add(props[0].Pose.PoseParameters[0]);
            }
        }

        return drawn;
    }

    /// <remarks>
    /// **The weapon's `m_PlayerPoseParams`, B876 session 5k** (*arithmetic*, the same fixture): the anim state sets them every
    /// update past `ShouldUpdateAnimState` (`tf_playeranimstate.cpp:414-417`), before and whatever the stun's branch. So a
    /// control-stunned player whose weapon's `r_hand_grip` goes 0.2 → 0.8 at 1.00 draws 0.8 throughout, while a player
    /// whose anim state stops updating from 1.04 (dead) draws the echo 0.8, 0.2, 0.716796875, 0.29140625.
    /// </remarks>
    [TestCase(true, new[] { 0.8f, 0.8f, 0.8f, 0.8f })]
    [TestCase(false, new[] { 0.8f, 0.2f, 0.716796875f, 0.29140625f })]
    public void LatchAnimationVariables_AWeaponsPlayerPoseParameterUnderAStun_IsWrittenWhileTheAnimStateUpdates(
        bool updates, float[] expected)
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [];
        List<float> drawn = [];

        models.Add(
            [Player(0f, true)],
            path => WithBodyPitchAndGrip(ModelFramesFixture.OneSecondLoop(path)));

        for (int frame = 15; frame <= 28; frame++)
        {
            float grip = frame >= 25 ? 0.8f : 0.2f;
            props.Clear();
            props.Add(Player(0f, frame < 25) with
            {
                Pose = Player(0f, frame < 25).Pose with
                {
                    AnimStateUpdates = updates || frame <= 25,
                    WeaponPoseParameters = [("R_Hand_Grip", grip)],
                },
            });
            models.LatchAnimationVariables(props, Frame(frame));

            // Untouched, the model draws the anim state's value: the weapon's raw value over 0..1.
            ScenePose pose = props[0].Pose;
            drawn.Add(pose.PoseParameters.Count == 0 ? grip : pose.PoseParameters[1]);
        }

        drawn.GetRange(10, 4).ShouldBe(expected, tolerance: 1e-6f);
    }

    /// <remarks>
    /// **A player's latch reads on across a forward skip's gap too** (B876 session 5m, item 3; `C_TFPlayer::UpdateClientSideAnimation`,
    /// `c_tf_player.cpp:4275-4303`): `body_pitch` written 0.2 at 1.0 s, 0.8 at 2.5 s, then at 4.0 s the anim state stops
    /// updating (dead) while the eye states 0.5. Reading on, the armed history's interpolation past its newest entry writes
    /// 0.8 and the latch keeps it; a caller that does not say reseeds at the 1.5 s gap from the written 0.5.
    /// </remarks>
    [TestCase(2.5d, 0.8f)]
    [TestCase(null, 0.5f)]
    public void LatchAnimationVariables_APlayerAcrossAForwardSkipsGap_ContinuesItsHistory(double? lastReadFrom, float drawn)
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [];
        models.Add([Player(0f, true)], path => WithBodyPitch(ModelFramesFixture.OneSecondLoop(path)));

        foreach ((double seconds, float eye, bool updates, double? from) in new[]
        {
            (1.0d, -0.2f, true, double.NegativeInfinity), (2.5d, -0.8f, true, 1d), (4.0d, -0.5f, false, lastReadFrom),
        })
        {
            models.FrameReadFrom = from;
            SceneProp player = Player(eye, true);
            props.Clear();
            props.Add(player with { Pose = player.Pose with { AnimStateUpdates = updates } });
            models.LatchAnimationVariables(props, seconds);
        }

        // Untouched, the model draws the anim state's written value, 0.5 (`PoseValues` of eye pitch −0.5).
        IReadOnlyList<float> values = props[0].Pose.PoseParameters;
        float value = values.Count == 0 ? 0.5f : values[0];
        value.ShouldBe(drawn, 1e-6f);
    }

    private static PropModels.ModelFrames WithBodyPitchAndGrip(PropModels.ModelFrames frames) =>
        frames with
        {
            Skinned = frames.Skinned! with
            {
                PoseParameters = [new StudioPoseParameter("body_pitch", 0f, 1f, 0f), new StudioPoseParameter("r_hand_grip", 0f, 1f, 0f)],
            },
        };

    private static PropModels.ModelFrames WithBodyPitch(PropModels.ModelFrames frames) =>
        frames with { Skinned = frames.Skinned! with { PoseParameters = [new StudioPoseParameter("body_pitch", 0f, 1f, 0f)] } };

    private static SceneProp Player(float eyePitch, bool writes) =>
        new(7, "models/player/soldier.mdl", SceneModelKind.Studio,
            new ScenePose { X = 100f, Speed = 0f, EyePitch = eyePitch, AnimStateWritesPose = writes }, null)
        {
            ClientSideAnimated = true,
        };

    /// <summary>A model set at a 1/40 s tick: an interpolation amount of 0.125 s.</summary>
    private static EntityModelSet Models() => new() { IntervalPerTick = 0.025f };

    private static List<float> Run(bool clientSide)
    {
        EntityModelSet models = Models();
        List<SceneProp> props = [];
        List<float> drawn = [];

        for (int frame = 15; frame <= 28; frame++)
        {
            SceneProp prop = Prop(frame >= 25 ? 0.8f : 0.2f) with { ClientSideAnimated = clientSide };
            props.Clear();
            props.Add(prop);
            models.LatchAnimationVariables(props, Frame(frame));

            if (frame >= 25)
            {
                drawn.Add(props[0].Pose.PoseParameters[0]);
            }
        }

        return drawn;
    }

    /// <summary>Frame <paramref name="index"/> of 0.04 s frames.</summary>
    private static double Frame(int index) => index / 25d;

    private static SceneProp Prop(float pose) =>
        new(7, "models/props_gameplay/resupply_locker.mdl", SceneModelKind.Studio, new ScenePose { X = 100f, PoseParameters = [pose] }, null)
        {
            ClientSideAnimated = true,
        };

    /// <summary>A prop stating <paramref name="value"/> in its one controller and its one overlay's weight.</summary>
    private static SceneProp Animated(float value)
    {
        SceneAnimationLayer layer = new(Order: 0, Sequence: 1, Cycle: 0.3f, Weight: value);
        SceneProp prop = Prop(0.2f);
        return prop with { Pose = prop.Pose with { BoneControllers = [value], LayerElements = [layer], Layers = [layer] } };
    }

    /// <summary><see cref="ModelFramesFixture.LoopAndStill"/> with its still sequence alone, as number 0.</summary>
    private static PropModels.ModelFrames StillFirst(string path)
    {
        PropModels.ModelFrames frames = ModelFramesFixture.LoopAndStill(path);
        PropModels.SkinnedModel skinned = frames.Skinned!;
        (int group, IReadOnlyList<StudioSequence> sequences) = skinned.Groups[0];
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups = [(group, [sequences[1]])];
        return frames with { Skinned = skinned with { Groups = groups, Sequences = StudioSequenceTable.Merge(groups) } };
    }
}
