using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A sequence change cross-fades rather than cutting.
/// </summary>
/// <remarks>
/// **`CSequenceTransitioner` keeps the OUTGOING sequence alive** on a change, with a window taken
/// from both sequences — <c>MIN( prevseqdesc.fadeouttime, seqdesc.fadeintime )</c>
/// (<c>sequence_Transitioner.cpp:46</c>) — and `MaintainSequenceTransitions` accumulates it over
/// the new one until its weight reaches zero (<c>c_baseanimating.cpp:1815</c>).
///
/// **Without it every sequence change is a CUT** (B286): a player who stops running snaps out of
/// the run pose in one frame, and a door that starts opening jumps to its first frame. Nothing
/// below this level notices, because each frame on its own is a correct pose of a correct sequence.
///
/// These assert on <see cref="EntityModelSet.LayersOf"/> — what the skeleton was HANDED, carried
/// rather than recomputed (B243).
/// </remarks>
public sealed class SequenceTransitionTests
{
    [Test]
    public void Instances_AfterASequenceChange_KeepsTheOldSequenceFading()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty(
            "nothing has changed yet, so there is nothing to fade");

        drawn[0] = Playing(sequence: 1);

        models.Instances(drawn, [], seconds: 0.05d);

        IReadOnlyList<PoseLayer> fading = models.LayersOf(4).ShouldNotBeNull();

        fading.Count.ShouldBe(1, "the sequence just left is still fading out");
        fading[0].Sequence.ShouldBe(0, "and it is the OLD sequence, not the new one");

        fading[0].Weight.ShouldBeGreaterThan(
            0f, "a quarter of the way through a 0.2 second window it still has weight");
    }

    /// <remarks>
    /// **The queue's roots go into the entity's own list, refilled each frame** (B589), as `m_animationQueue` is the
    /// entity's vector. It was a new list per entity per frame. The control is the content: the second frame's list holds
    /// the fading root, so the same list was refilled rather than left empty.
    /// </remarks>
    [Test]
    public void Instances_TwoFramesOfOneEntity_RefillTheSameTransitionList()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        IReadOnlyList<FadingRoot> first = models.TransitionsOf(4).ShouldNotBeNull();
        first.ShouldBeEmpty("nothing has changed yet");

        drawn[0] = Playing(sequence: 1);
        models.Instances(drawn, [], seconds: 0.05d);

        IReadOnlyList<FadingRoot> second = models.TransitionsOf(4).ShouldNotBeNull();
        second.ShouldBeSameAs(first, "the entity's own list, refilled, not a new one");
        second.Single().Sequence.ShouldBe(0, "and it holds the sequence just left");
    }

    /// <remarks>
    /// **The control that makes the test above about TIME rather than about change.** Past the fade
    /// window the entry is removed rather than accumulated at no weight, which is what stops the
    /// queue growing — `else m_animationQueue.Remove( i )` (`sequence_Transitioner.cpp:113`).
    /// </remarks>
    [Test]
    public void Instances_OnceTheFadeWindowHasClosed_DropsTheOldSequence()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1);

        models.Instances(drawn, [], seconds: 0.05d);
        models.LayersOf(4).ShouldNotBeNull().ShouldNotBeEmpty("still inside the window");

        models.Instances(drawn, [], seconds: 5d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty(
            "five seconds is far past any authored fade, and a finished entry leaves the queue");
    }

    /// <remarks>
    /// **The weight falls as the window closes**, which is the difference between a cross-fade and
    /// simply drawing two sequences. A test that only checked presence would pass against a layer
    /// stuck at full weight, which would look like the old sequence never leaving.
    /// </remarks>
    [Test]
    public void Instances_AsTheWindowCloses_TheOldSequenceLosesWeight()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1);

        models.Instances(drawn, [], seconds: 0.05d);
        float early = models.LayersOf(4).ShouldNotBeNull().Single().Weight;

        models.Instances(drawn, [], seconds: 0.15d);
        float late = models.LayersOf(4).ShouldNotBeNull().Single().Weight;

        late.ShouldBeLessThan(early, "the fade is a curve, not a switch");
    }

    /// <remarks>
    /// **A sequence can change without its NUMBER changing, and that is what the parity is for.**
    /// `CheckForSequenceChange` triggers on
    /// <c>currentblend-&gt;m_nSequence != nCurSequence || bForceNewSequence</c>
    /// (<c>sequence_Transitioner.cpp:38</c>), and `bForceNewSequence` is
    /// <c>m_nNewSequenceParity != m_nPrevNewSequenceParity</c>
    /// (<c>c_baseanimating.cpp:1831</c>) — a counter the server bumps on every `SetSequence`, so a
    /// cabinet opened twice restarts twice and only the counter says the second one began.
    ///
    /// **Comparing sequence numbers alone makes a replay SNAP.** The parity itself is compared, as the engine compares it
    /// (B880), not the timeline's `AnimationStartSeconds`, which is the same event one hop later but counts a wrap.
    /// </remarks>
    [Test]
    public void Instances_WhenTheSameSequenceRestarts_KeepsTheOutgoingInstanceFading()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 0, startedAt: 0.05d, parity: 1);

        models.Instances(drawn, [], seconds: 0.05d);

        IReadOnlyList<PoseLayer> fading = models.LayersOf(4).ShouldNotBeNull();

        fading.Count.ShouldBe(1, "the instance that just ended is still fading out");
        fading[0].Sequence.ShouldBe(0, "and it is the same sequence, playing its previous run");
    }

    /// <remarks>
    /// **The control, and without it the test above passes on any prop seen twice.** The same
    /// sequence at the same start time is not a restart and must queue nothing — which is also
    /// what stops every entity accumulating a fade on every frame it is drawn.
    /// </remarks>
    [Test]
    public void Instances_WhenNothingRestarted_QueuesNothing()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);
        models.Instances(drawn, [], seconds: 0.05d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty(
            "nothing began again, so there is nothing to fade");
    }

    /// <remarks>
    /// **The half of `CheckForSequenceChange` that was quoted here and not run** (B346):
    ///
    /// <code>
    ///   if ((seqdesc.flags &amp; STUDIO_SNAP) || !bInterpolate )
    ///       m_animationQueue.RemoveAll();
    /// </code>
    ///
    /// `bInterpolate` is `!IsNoInterpolationFrame()` (`c_baseanimating.cpp:1832`), which is the
    /// networked `m_ubInterpolationFrame` parity holding still (`c_baseentity.h:2166`). TF2 bumps
    /// it when a dead player becomes respawnable (`tf_player.cpp:14005`) and `CBaseEntity::Teleport`
    /// bumps it for every entity given a new position (`baseentity.cpp:4955`).
    ///
    /// A transition only exists when the sequence changed, so this bites exactly where the two
    /// coincide — which is what a respawn is: without it the pre-death pose fades into the spawn
    /// animation instead of cutting.
    /// </remarks>
    [Test]
    public void Instances_WhenTheEntityJumped_QueuesNothingRatherThanFading()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        // The sequence changes AND the entity jumped, in the same update.
        drawn[0] = Playing(sequence: 1, jumpedAt: 0.05d, noInterp: true);

        models.Instances(drawn, [], seconds: 0.05d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty(
            "the entity teleported, so the engine cuts to the new sequence rather than fading");

        models.QueuesClearedByADiscontinuity.ShouldBe(
            1, "and it was cleared for that reason rather than by STUDIO_SNAP");
    }

    /// <remarks>
    /// **The control, and it is what makes the test above about the JUMP.** The same sequence
    /// change from an update that did not toggle the parity must still fade — otherwise a guard that cleared the queue
    /// unconditionally would satisfy the assertion above and no cross-fade would ever survive. The stamp is set, so a
    /// guard that read "ever jumped" fails here too.
    /// </remarks>
    [Test]
    public void Instances_WhenTheEntityDidNotJump_StillFades()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [Playing(sequence: 0, jumpedAt: 0.05d)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        // The stamp is unchanged between the two frames — an entity that jumped once, earlier,
        // and has not jumped since.
        drawn[0] = Playing(sequence: 1, jumpedAt: 0.05d);

        models.Instances(drawn, [], seconds: 0.05d);

        models.LayersOf(4).ShouldNotBeNull().Count.ShouldBe(
            1, "the stamp did not move, so this is an ordinary sequence change");

        models.QueuesClearedByADiscontinuity.ShouldBe(0);
    }

    /// <summary>
    /// **A jump on a culled frame does not cut a later change** (B880 review 2, Fable and Sonnet): set up at 0; the entity
    /// jumps at 0.05 while culled; at 0.1 an update changes the sequence, drawn, without toggling. That update's
    /// `PreDataUpdate` copies the interpolation parity's old value (`c_baseentity.cpp:2198`), so `IsNoInterpolationFrame()`
    /// is false and `CheckForSequenceChange` pushes (`sequence_Transitioner.cpp:41-63`): one fading root, no clear. A jump
    /// compared against the last SETUP (review 1's defect) cleared it.
    /// </summary>
    [Test]
    public void Instances_AJumpWhileCulledThenAChangeDrawn_Fades()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 0, jumpedAt: 0.05d, noInterp: true);
        models.Instances(drawn, [], seconds: 0.05d, frustum: LookingAwayFromTheOrigin());
        models.Posed.ShouldBe(0, "the control on the cull: nothing reached SetupBones");

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.05d);
        models.Instances(drawn, [], seconds: 0.1d);

        models.LayersOf(4).ShouldNotBeNull().Count.ShouldBe(1);
        models.QueuesClearedByADiscontinuity.ShouldBe(0);
    }

    /// <summary>
    /// **A jump inside a skip does not cut the first drawn change after it** (B880 review 2, the cavecrew reviewer): set up
    /// at 0; a skip's frames (<see cref="EntityModelSet.SimulatesOnly"/>) at 0.03 with the jump and 0.06 with no update
    /// since; at 0.1 drawn, the sequence changed by a later, non-toggling update. As above, the engine pushes: one root, no
    /// clear.
    /// </summary>
    [Test]
    public void Instances_AJumpInsideASkipThenAChangeDrawn_Fades()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 0, jumpedAt: 0.03d, noInterp: true);
        Skip(models, drawn, 0.03d, 0.06d);

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.03d);
        models.Instances(drawn, [], seconds: 0.1d);

        models.LayersOf(4).ShouldNotBeNull().Count.ShouldBe(1);
        models.QueuesClearedByADiscontinuity.ShouldBe(0);
    }

    /// <summary>
    /// **A jump and a change in one update, culled, then drawn before another update, CUTS** (B880 review 3; Fable,
    /// Sonnet, the cavecrew reviewer). Set up at 0 on sequence 0; at 0.05 one update changes the sequence and toggles the
    /// parity, culled; at 0.1 drawn, no update since. `IsNoInterpolationFrame()` still holds — the old parity is copied
    /// only in the next update's `PreDataUpdate` (`c_baseentity.h:2164-2167`, `c_baseentity.cpp:2198`) — so the setup's
    /// `CheckForSequenceChange` empties the queue (`c_baseanimating.cpp:1832`, `sequence_Transitioner.cpp:43-47`): no
    /// fading root, one clear by a discontinuity. A per-frame jump faded from the old pose here.
    /// </summary>
    [Test]
    public void Instances_AJumpAndAChangeCulledThenDrawnBeforeAnotherUpdate_Cuts()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.05d, noInterp: true);
        models.Instances(drawn, [], seconds: 0.05d, frustum: LookingAwayFromTheOrigin());
        models.Posed.ShouldBe(0, "the control on the cull: nothing reached SetupBones");

        models.Instances(drawn, [], seconds: 0.1d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty("still a no-interpolation frame, so the setup cuts");
        models.QueuesClearedByADiscontinuity.ShouldBe(1);
    }

    /// <summary>
    /// **The control: a later update that does not toggle, before the draw, FADES.** As above, but an update at 0.1
    /// restates the parity: its `PreDataUpdate` copies the old value, so the setup at 0.1 pushes — one fading root, no
    /// clear.
    /// </summary>
    [Test]
    public void Instances_AJumpAndAChangeCulledThenALaterUpdateDrawn_Fades()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.05d, noInterp: true);
        models.Instances(drawn, [], seconds: 0.05d, frustum: LookingAwayFromTheOrigin());
        models.Posed.ShouldBe(0, "the control on the cull: nothing reached SetupBones");

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.05d);
        models.Instances(drawn, [], seconds: 0.1d);

        models.LayersOf(4).ShouldNotBeNull().Count.ShouldBe(1);
        models.QueuesClearedByADiscontinuity.ShouldBe(0);
    }

    /// <summary>
    /// **The skip variant: a jump and a change in one update inside a skip, drawn before another update, CUTS** — as
    /// <see cref="Instances_AJumpAndAChangeCulledThenDrawnBeforeAnotherUpdate_Cuts"/>, with the update's frames a skip's.
    /// </summary>
    [Test]
    public void Instances_AJumpAndAChangeInsideASkipThenDrawnBeforeAnotherUpdate_Cuts()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.03d, noInterp: true);
        Skip(models, drawn, 0.03d, 0.06d);

        models.Instances(drawn, [], seconds: 0.1d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty("still a no-interpolation frame, so the setup cuts");
        models.QueuesClearedByADiscontinuity.ShouldBe(1);
    }

    /// <summary>
    /// **The skip variant's control: a later non-toggling update before the draw FADES.**
    /// </summary>
    [Test]
    public void Instances_AJumpAndAChangeInsideASkipThenALaterUpdateDrawn_Fades()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.03d, noInterp: true);
        Skip(models, drawn, 0.03d, 0.06d);

        drawn[0] = Playing(sequence: 1, jumpedAt: 0.03d);
        models.Instances(drawn, [], seconds: 0.1d);

        models.LayersOf(4).ShouldNotBeNull().Count.ShouldBe(1);
        models.QueuesClearedByADiscontinuity.ShouldBe(0);
    }

    /// <summary>
    /// A skip's frames (<see cref="EntityModelSet.SimulatesOnly"/>), with the control that each simulated the entity and ran
    /// no transitioner: <see cref="EntityModelSet.SequenceChangesSeen"/> does not move, where a change inside the skip would
    /// move it if the skip compared sequences.
    /// </summary>
    private static void Skip(EntityModelSet models, List<SceneProp> drawn, params double[] seconds)
    {
        int seen = models.SequenceChangesSeen;
        models.SimulatesOnly = true;

        foreach (double at in seconds)
        {
            models.Instances(drawn, [], seconds: at);
            models.Simulated.ShouldBe(1, "the control on the skip: the entity was simulated");
            models.SequenceChangesSeen.ShouldBe(seen, "the control on the skip: no transitioner ran");
        }

        models.SimulatesOnly = false;
    }

    /// <summary>
    /// **The transitioner is updated only where the bones are set up** (B880): `MaintainSequenceTransitions` runs inside
    /// `StandardBlendingRules` (`c_baseanimating.cpp:1990`), which `SetupBones` alone calls, and `UpdateCurrent` stamps
    /// the current blend's `m_flLayerAnimtime` there (`sequence_Transitioner.cpp:94-97`). Set up at 0, culled to 4.9,
    /// the sequence changes at 4.95 (culled), set up at 5.0: `CheckForSequenceChange` pushes the outgoing sequence as
    /// the setup at 0 left it (`:36-65`), and five seconds past a 0.2 second window it is removed (`:103-113`). Nothing
    /// fades. Updated on every simulated frame, the outgoing sequence was stamped 4.9 and still faded at 5.0.
    /// </summary>
    [Test]
    public void Instances_ASequenceChangeWhileCulled_FadesFromTheLastSetup()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        foreach (double seconds in new[] { 0.5d, 1d, 2d, 3d, 4d, 4.9d })
        {
            models.Instances(drawn, [], seconds: seconds, frustum: LookingAwayFromTheOrigin());
        }

        drawn[0] = Playing(sequence: 1);
        models.Instances(drawn, [], seconds: 4.95d, frustum: LookingAwayFromTheOrigin());
        models.Posed.ShouldBe(0, "the control on the cull: nothing reached SetupBones");
        models.Instances(drawn, [], seconds: 5d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty("faded from the setup at 0, five seconds ago");
    }

    /// <summary>
    /// **The control: drawn throughout, the same change fades** — the setup at 4.9 stamped the outgoing sequence, and the
    /// change at 4.95 pushed it; at 5.0 it is a tenth of a second into its 0.2 second window.
    /// </summary>
    [Test]
    public void Instances_ASequenceChangeWhileDrawn_FadesFromTheFrameBefore()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());

        foreach (double seconds in new[] { 0d, 0.5d, 1d, 2d, 3d, 4d, 4.9d })
        {
            models.Instances(drawn, [], seconds: seconds);
        }

        drawn[0] = Playing(sequence: 1);
        models.Instances(drawn, [], seconds: 4.95d);
        models.Instances(drawn, [], seconds: 5d);

        models.LayersOf(4).ShouldNotBeNull().Single().Sequence.ShouldBe(0, "pushed at the 4.95 setup with the 4.9 setup's cycle, still fading");
    }

    /// <summary>
    /// **A wrap the setups did not see forces nothing** (B880): `bForceNewSequence` is `m_nNewSequenceParity !=
    /// m_nPrevNewSequenceParity` (`c_baseanimating.cpp:1831`), the parity at the last setup (`:1835`). Set up at 0 with
    /// parity 0; culled while the server starts the sequence eight times (parity 1 to 7, then 0 — the 3-bit counter,
    /// `:5574`); set up at 0.1: the parity equals the setup's and the sequence number is the same, so nothing is pushed.
    /// The timeline's start time moved — reading it instead faded a restart the engine does not see.
    /// </summary>
    [Test]
    public void Instances_EightRestartsWhileCulled_QueueNothing()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0, clientSide: false)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        // A server-animated prop: a client-side-animated one also runs `CheckForSequenceChange` at each update
        // (`ClientSideAnimationChanged`, `c_baseanimating.cpp:4729-4734`, `:5110-5127`), which this test is not about (B883).
        for (int start = 1; start <= 8; start++)
        {
            drawn[0] = Playing(sequence: 0, startedAt: start / 100d, parity: start & 7, clientSide: false);
            models.Instances(drawn, [], seconds: start / 100d, frustum: LookingAwayFromTheOrigin());
            models.Posed.ShouldBe(0, "the control on the cull: nothing reached SetupBones");
        }

        models.Instances(drawn, [], seconds: 0.1d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty("the parity came back to the setup's: no forced change");
    }

    /// <summary>
    /// **A new model empties the transitioner** (B880 review 1, the cavecrew reviewer): `OnNewModel` runs
    /// `m_SequenceTransitioner.RemoveAll()` (`c_baseanimating.cpp:1026`), the current blend with it, so the next setup
    /// pushes nothing of the old model's sequence. The same change on the same model fades (the control,
    /// <see cref="Instances_AfterASequenceChange_KeepsTheOldSequenceFading"/>).
    /// </summary>
    [Test]
    public void Instances_ASequenceChangeWithANewModel_FadesNothing()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1, path: "models/props_gameplay/resupply_locker_other.mdl");
        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0.05d);

        models.LayersOf(4).ShouldNotBeNull().ShouldBeEmpty("the new model's transitioner starts empty");
    }

    /// <summary>
    /// **The outgoing sequence keeps the playback rate its last setup stamped** (B880 review 1, Fable): `UpdateCurrent`
    /// writes `m_flPlaybackRate` with the cycle and animtime (`sequence_Transitioner.cpp:94-97`), and the push carries it.
    /// Set up at 0 at rate 1; at 0.05 the sequence changes and the rate is 2. The fading sequence advances 0.05 s at rate 1
    /// from cycle 0 — 0.05 on this one-second loop — where this frame's rate would make it 0.1.
    /// </summary>
    [Test]
    public void Instances_TheOutgoingSequence_AdvancesAtTheLastSetupsRate()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Playing(sequence: 0)];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        drawn[0] = Playing(sequence: 1, rate: 2f);
        models.Instances(drawn, [], seconds: 0.05d);

        models.LayersOf(4).ShouldNotBeNull().Single().Cycle.ShouldBe(0.05f, 1e-4f);
    }

    /// <summary>A camera 200 units along +X looking further along it, so the prop at the origin is behind it.</summary>
    private static ViewFrustum LookingAwayFromTheOrigin() =>
        ViewFrustum.PerspectiveFromAspect(
            origin: (200f, 0f, 0f),
            forward: (1f, 0f, 0f),
            right: (0f, -1f, 0f),
            up: (0f, 0f, 1f),
            nearZ: 7f,
            farZ: 1000f,
            fovX: 90f,
            aspect: 1f);

    /// <summary>A prop playing one sequence, client-side animated so its cycle advances.</summary>
    /// <param name="sequence">Which sequence it plays.</param>
    /// <param name="startedAt">
    /// When that run of the animation began — the timeline's record of the restart signal.
    /// </param>
    /// <param name="jumpedAt">
    /// When the entity last teleported or respawned — the timeline's record of the no-interp
    /// parity moving (B346). Zero means never, which is what an entity that stays put reports.
    /// </param>
    /// <param name="noInterp">
    /// Whether the newest update toggled the no-interp parity — `IsNoInterpolationFrame()` (B880 review 3).
    /// </param>
    /// <param name="parity">`m_nNewSequenceParity` as the update states it, which the server bumps on every start.</param>
    /// <returns>The prop.</returns>
    /// <param name="rate">`m_flPlaybackRate`.</param>
    /// <param name="clientSide">Whether the prop animates itself (`m_bClientSideAnimation`).</param>
    /// <param name="path">Its model.</param>
    internal static SceneProp Playing(
        int sequence, double startedAt = 0d, double jumpedAt = 0d, int parity = 0, float rate = 1f, bool clientSide = true,
        string path = "models/props_gameplay/resupply_locker.mdl", bool noInterp = false) =>
        new(
            4,
            path,
            ScenePropTrack.Classify(path),
            new ScenePose
            {
                Sequence = sequence,
                Cycle = 0f,
                AnimationStartSeconds = startedAt,
                DiscontinuitySeconds = jumpedAt,
                NoInterpolationFrame = noInterp,
                NewSequenceParity = parity,
                PlaybackRate = rate,
            },
            null,
            ClientSideAnimated: clientSide);

    /// <summary>A model with three sequences and real animation bytes behind them.</summary>
    /// <remarks>
    /// **Real bytes, because a transition is arithmetic on time.** The default empty studio bytes
    /// report one frame at zero cycles a second, so a faded sequence could not advance and the
    /// weight curve would be the only thing under test.
    ///
    /// **The fade window comes from the sequence descriptors**, which these bytes do not carry — so
    /// `FadeIn` and `FadeOut` read zero here and the transition would never start. The fixture
    /// writes both fields for every sequence, which is what makes this a test of the transition
    /// rather than of an absent one.
    /// </remarks>
    internal static PropModels.ModelFrames Frames()
    {
        PropModels.SkinnedModel model = SyntheticSkinnedModel.With("first", "second", "third");

        return new PropModels.ModelFrames(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)>
            {
                [0] = (0, 1, 0f),
            },
            [0],
            [true],
            Skinned: model with
            {
                Models = [AnimatedStudioBytes.OneSecondLoop(animations: 3, sequences: 3)],
            })
        {
            // Render bounds, so a frustum can judge it (B880's culled tests); with none the cull draws it.
            HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
        };
    }
}
