using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// B876 session 5i, item 2: a client-side-animated entity's overlay elements are latched every frame like its pose
/// parameters (`c_baseanimatingoverlay.cpp:107`, `LATCH_ANIMATION_VAR`), blended as a `C_AnimationLayer`
/// (`animationlayer.h:111-170`: the weight always linear, the cycle splined, the rest the newer's), and rewritten by
/// `CheckForLayerChanges` (`c_baseanimatingoverlay.cpp:207-290`) when a bracket straddles a sequence change.
/// </summary>
public sealed class LayerLatchConformanceTests
{
    private const double Amount = 0.1d;

    /// <remarks>
    /// *Arithmetic*: weight settled at 0.8, the wire's 0.4 before the 1.00 frame, 0.04 s frames, 0.1 s amount. 1.00 draws
    /// 0.4 and latches (0.96, 0.4); 1.04: target 0.94 between (0.92, 0.8) and (0.96, 0.4), frac 0.5, LINEAR: 0.6 (a spline
    /// over the third sample 0.8 would give 0.55); 1.08: target 0.98 between (0.96, 0.4) and (1.00, 0.6): 0.5; 1.12: target
    /// 1.02 between (1.00, 0.6) and (1.04, 0.5): 0.55.
    /// </remarks>
    [Test]
    public void InterpolateAndLatch_AnOverlayWeightChange_EchoesLinearly()
    {
        List<float> drawn = [];
        float[] live = Element(sequence: 1, cycle: 0.3f, weight: 0.8f, prevCycle: 0.25f);
        FrameLatchedArray latch = new(live, Frame(15));

        for (int frame = 15; frame <= 28; frame++)
        {
            if (frame == 25)
            {
                live[FrameLatchedArray.LayerWeight] = 0.4f;
            }

            latch.InterpolateAndLatch(Frame(frame), Amount, live, [], FrameLatchedArray.LayerKinds);

            if (frame >= 25)
            {
                drawn.Add(live[FrameLatchedArray.LayerWeight]);
                live[FrameLatchedArray.LayerCycle].ShouldBe(0.3f, 1e-6f, "the cycle did not move");
            }
        }

        drawn.ShouldBe([0.4f, 0.6f, 0.5f, 0.55f], tolerance: 1e-5f);
    }

    /// <remarks>
    /// *Arithmetic*: settled on sequence 1 at cycle 0.5 (prev 0.45), weight 1, 0.04 s frames, 0.1 s amount; the wire's
    /// sequence 2, cycle 0.1, prev cycle 0.05 before the 1.00 frame, which draws the wire. 1.04, armed: target 0.94 between
    /// (0.92, sequence 1, cycle 0.5) and (0.96, sequence 2, cycle 0.1), third sample 0.5, frac 0.5 —
    /// `Hermite_Spline( 0.5, 0.5, 0.1, 0.5 )` = 0.35, latched at 1.00. Then the guard at 1.04: the same bracket straddles
    /// the change, so `pPrev1` (0.92) becomes sequence 2 at the head's prev cycle 0.05, and `pPrev2` (0.88) a cycle at
    /// `num = (0.88 − 0.92) / (0.96 − 0.92) = −1` between 0.05 and 0.1: 0.0; re-interpolated, `Hermite_Spline( 0, 0.05,
    /// 0.1, 0.5 )` = 0.075. The sequence drawn is the newer's, 2, throughout.
    /// </remarks>
    [Test]
    public void CheckForLayerChanges_ABracketAcrossASequenceChange_RewritesTheOlderEntries()
    {
        float[] live = Element(sequence: 1, cycle: 0.5f, weight: 1f, prevCycle: 0.45f);
        FrameLatchedArray latch = new(live, Frame(15));
        bool looping = false;
        List<(float Cycle, bool Fired)> drawn = [];

        for (int frame = 15; frame <= 26; frame++)
        {
            if (frame == 25)
            {
                live[FrameLatchedArray.LayerSequence] = 2f;
                live[FrameLatchedArray.LayerCycle] = 0.1f;
                live[FrameLatchedArray.LayerPrevCycle] = 0.05f;
            }

            latch.InterpolateAndLatch(Frame(frame), Amount, live, [false, looping, false, false, false], FrameLatchedArray.LayerKinds);
            bool fired = latch.CheckForLayerChanges(Frame(frame), Amount, live, ref looping, _ => false);

            if (frame >= 25)
            {
                drawn.Add((live[FrameLatchedArray.LayerCycle], fired));
                live[FrameLatchedArray.LayerSequence].ShouldBe(2f);
            }
        }

        drawn[0].Fired.ShouldBeFalse("the 1.00 bracket is all sequence 1");
        drawn[0].Cycle.ShouldBe(0.1f);
        drawn[1].Fired.ShouldBeTrue();
        drawn[1].Cycle.ShouldBe(0.075f, 1e-5f);
    }

    [Test]
    public void CheckForLayerChanges_ALoopingSequence_SetsTheElementsFlag()
    {
        float[] live = Element(sequence: 1, cycle: 0.9f, weight: 1f, prevCycle: 0.85f);
        FrameLatchedArray latch = new(live, Frame(15));
        bool looping = false;

        for (int frame = 15; frame <= 26; frame++)
        {
            if (frame == 25)
            {
                live[FrameLatchedArray.LayerSequence] = 2f;
            }

            latch.InterpolateAndLatch(Frame(frame), Amount, live, [false, looping, false, false, false], FrameLatchedArray.LayerKinds);
            latch.CheckForLayerChanges(Frame(frame), Amount, live, ref looping, sequence => sequence == 2);
        }

        looping.ShouldBeTrue("`SetLooping( IsSequenceLooping( hdr, pHead->m_nSequence ) )`, :277");
    }

    /// <remarks>
    /// Through the scene at a 1/40 s tick, amount 0.125 s (*arithmetic*): 1.00 draws the wire's 0.4, latched at 0.96; 1.04:
    /// target 0.915 between (0.88, 0.8) and (0.92, 0.8): 0.8, armed, so it overwrites the wire; 1.08: target 0.955 between
    /// (0.92, 0.8) and (0.96, 0.4), frac 0.875: 0.45; 1.12: target 0.995 between (0.96, 0.4) and (1.00, 0.8): 0.75.
    /// </remarks>
    [Test]
    public void LatchAnimationVariables_AClientSidePropsOverlay_DrawsTheEcho()
    {
        Run(clientSide: true).ShouldBe([0.4f, 0.8f, 0.45f, 0.75f], tolerance: 1e-5f);
    }

    [Test]
    public void LatchAnimationVariables_AServerAnimatedPropsOverlay_DrawsTheWire()
    {
        Run(clientSide: false).ShouldBe([0.4f, 0.4f, 0.4f, 0.4f]);
    }

    /// <remarks>
    /// `ResizeAnimationLayerCallback` (`c_baseanimatingoverlay.cpp:67-111`) keeps element 0's watcher when a second element
    /// arrives at 1.04, so its echo runs on as without the resize: 0.4, 0.8, 0.45, 0.75. Restarting it from the wire would
    /// draw 0.4 at 1.04. The added element, with no history, draws the wire's 0.9 on its first frame.
    /// </remarks>
    [Test]
    public void LatchAnimationVariables_AnOverlayAddedMidEcho_KeepsTheSurvivorsEcho()
    {
        List<float> addedFirst = [];

        Run(clientSide: true, addedFrom: 26, added: addedFirst).ShouldBe([0.4f, 0.8f, 0.45f, 0.75f], tolerance: 1e-5f);
        addedFirst[0].ShouldBe(0.9f);
    }

    /// <remarks>Removing the second element keeps element 0's watcher too: its echo is unchanged.</remarks>
    [Test]
    public void LatchAnimationVariables_AnOverlayRemovedMidEcho_KeepsTheSurvivorsEcho()
    {
        Run(clientSide: true, addedFrom: 0, addedUntil: 26).ShouldBe([0.4f, 0.8f, 0.45f, 0.75f], tolerance: 1e-5f);
    }

    /// <summary>
    /// **The decoded half, through a demo** (B876 item 3; replaces the real specimen no searched demo held): a
    /// client-side-animated prop whose one overlay's weight drops from 0.8 to 0.4 at tick 25. `PropsAt` hands each tick
    /// the wire's live weight (no interpolation; the latch is the scene's), and the scene latches it frame by frame to the
    /// same values as a prop stated by hand with that weight — the echo `LatchAnimationVariables_AClientSidePropsOverlay_DrawsTheEcho`
    /// proves by arithmetic. At least one frame draws a weight the wire never sent.
    /// </summary>
    [Test]
    public void LatchAnimationVariables_AnOverlayDecodedFromADemo_DrawsWhatTheStatedPropDraws()
    {
        const string model = "models/buildables/teleporter.mdl";
        int[] ticks = [.. System.Linq.Enumerable.Range(15, 14)];
        float wire(int tick) => tick >= 25 ? 0.4f : 0.8f;
        DemoTimeline timeline = DemoTimeline.Build(Core.Tests.SyntheticAnimatingProp.OverlayDemo(
            ["", model],
            clientSideAnimated: true,
            [.. System.Linq.Enumerable.Select(ticks, tick => (float?)wire(tick))],
            [.. System.Linq.Enumerable.Select(ticks, tick => (tick, 1, new[] { 0f, 0f }, (float?)null, (int?)null))]));
        EntityModelSet decodedModels = new() { IntervalPerTick = 0.015f };
        EntityModelSet statedModels = new() { IntervalPerTick = 0.015f };
        List<SceneProp> decoded = [];
        List<SceneProp> stated = [];
        bool echoed = false;

        foreach (int tick in ticks)
        {
            decoded.Clear();
            timeline.PropsAt(tick, decoded);
            SceneProp prop = decoded.ShouldHaveSingleItem();
            prop.ClientSideAnimated.ShouldBeTrue();
            prop.Pose.Layers.ShouldHaveSingleItem().Weight.ShouldBe(wire(tick), $"tick {tick}");

            SceneAnimationLayer layer = new(Order: 0, Sequence: 1, Cycle: 0.3f, Weight: wire(tick));
            stated.Clear();
            stated.Add(new SceneProp(
                prop.EntityIndex, model, SceneModelKind.Studio, prop.Pose with { LayerElements = [layer], Layers = [layer] }, null)
            {
                ClientSideAnimated = true,
            });

            decodedModels.LatchAnimationVariables(decoded, tick * 0.015d);
            statedModels.LatchAnimationVariables(stated, tick * 0.015d);

            float drawn = decoded[0].Pose.Layers[0].Weight;
            drawn.ShouldBe(stated[0].Pose.Layers[0].Weight, $"tick {tick}");
            echoed |= drawn.CompareTo(wire(tick)) != 0;
        }

        echoed.ShouldBeTrue();
    }

    private static List<float> Run(bool clientSide, int addedFrom = int.MaxValue, int addedUntil = int.MaxValue, List<float>? added = null)
    {
        EntityModelSet models = new() { IntervalPerTick = 0.025f };
        List<SceneProp> props = [];
        List<float> drawn = [];

        for (int frame = 15; frame <= 28; frame++)
        {
            SceneAnimationLayer layer = new(Order: 0, Sequence: 1, Cycle: 0.3f, Weight: frame >= 25 ? 0.4f : 0.8f);
            bool two = frame >= addedFrom && frame < addedUntil;
            SceneAnimationLayer[] elements = two ? [layer, new SceneAnimationLayer(Order: 1, Sequence: 1, Cycle: 0.6f, Weight: 0.9f)] : [layer];
            props.Clear();
            props.Add(new SceneProp(
                7, "models/buildables/teleporter.mdl", SceneModelKind.Studio,
                new ScenePose { X = 100f, LayerElements = elements, Layers = elements }, null)
            {
                ClientSideAnimated = clientSide,
            });
            models.LatchAnimationVariables(props, Frame(frame));

            if (frame >= 25)
            {
                drawn.Add(props[0].Pose.Layers[0].Weight);
            }

            if (two && props[0].Pose.Layers.Count > 1)
            {
                added?.Add(props[0].Pose.Layers[1].Weight);
            }
        }

        return drawn;
    }

    /// <summary>
    /// `Lerp_Clamp( C_AnimationLayer&amp; )` (`animationlayer.h:172-180`) clamps the weight to [-5, 5] and leaves `m_nOrder`,
    /// a plain `int`, alone (`:34-41`): a weight of 4 and an order of 9 draw as they are.
    /// </summary>
    /// <remarks>
    /// *Arithmetic*: <see cref="InterpolateAndLatch_AnOverlayWeightChange_EchoesLinearly"/>'s frames with the weight 4 then
    /// 3, so its drawn 0.55 at 1.12, a quarter of the way from 0.4 to 1.0 by 0.15 / 0.4, is 3 + 0.375 = 3.375.
    /// </remarks>
    [Test]
    public void InterpolateAndLatch_AWeightAndOrderInsideTheirLimits_AreNotClamped()
    {
        float[] live = Element(sequence: 1, cycle: 0.3f, weight: 4f, prevCycle: 0.25f);
        live[FrameLatchedArray.LayerOrder] = 9f;
        FrameLatchedArray latch = new(live, Frame(15));

        for (int frame = 15; frame <= 28; frame++)
        {
            if (frame == 25)
            {
                live[FrameLatchedArray.LayerWeight] = 3f;
            }

            latch.InterpolateAndLatch(Frame(frame), Amount, live, [], FrameLatchedArray.LayerKinds);
        }

        live[FrameLatchedArray.LayerWeight].ShouldBe(3.375f, 0.0001f);
        (live[FrameLatchedArray.LayerOrder], live[FrameLatchedArray.LayerPrevCycle]).ShouldBe((9f, 0.25f));
    }

    private static float[] Element(int sequence, float cycle, float weight, float prevCycle)
    {
        float[] element = new float[FrameLatchedArray.LayerComponents];
        element[FrameLatchedArray.LayerSequence] = sequence;
        element[FrameLatchedArray.LayerCycle] = cycle;
        element[FrameLatchedArray.LayerWeight] = weight;
        element[FrameLatchedArray.LayerPrevCycle] = prevCycle;
        return element;
    }

    /// <summary>Frame <paramref name="index"/> of 0.04 s frames.</summary>
    private static double Frame(int index) => index / 25d;
}
