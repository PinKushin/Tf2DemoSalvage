using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// That a corpse's bones actually come from physics when it is drawn (B58, D146).
/// </summary>
/// <remarks>
/// **Every part of the ragdoll path has its own green suite and none of them prove this one.**
/// `RagdollBody.PoseInto`, `IvpEnvironment.Simulate`, `RagdollSimulation`, `CorpsePhysics.Advance` —
/// all covered, and all of them pass whether or not `EntityModelSet.Instances` ever reaches them.
/// That gap is the shape this project has shipped three no-ops in, each with a green suite
/// (`docs/memory/output-level-assertion-or-it-is-not-done.md`).
///
/// **Synthetic rather than against a real demo (D38).** The model is built here, so the test knows
/// the right answer instead of comparing two readings of the same file — and it runs in
/// milliseconds where a corpus test would need the game installed and could only skip without it.
/// </remarks>
public sealed class CorpsePhysicsWiringTests
{
    /// <remarks>
    /// **The wiring assertion, and it needs TWO moments.** A corpse is seeded at the tick it is
    /// first drawn at, so a single draw correctly steps nothing — the first version of this test
    /// asserted `Steps &gt; 0` after one draw and failed against working code. Advancing the clock
    /// is what makes stepping observable.
    ///
    /// **The count is the value `CorpsePhysics` itself used**, carried out rather than recomputed
    /// (B243). A second later at 66 ticks a second is 66 steps, which is also the assertion that
    /// the clock is the DEMO's and not the frame's.
    /// </remarks>
    /// <remarks>
    /// **Above Valve, kept by the owner (D250):** TF2 makes no ragdoll for a corpse created while a demo skip ran
    /// (`m_bCreatedWhilePlaybackSkipping`, `c_tf_player.cpp:583`, `:1190-1193`), so after a jump the bodies of players who
    /// died inside it are not drawn. Here such a corpse is simulated from its death tick at the landing: first drawn at tick
    /// 400, five seconds after its death at 66, it has a simulation and has fallen from its death spot.
    /// </remarks>
    [Test]
    public void Instances_ACorpseBornInsideAJumpsSkip_IsSimulatedFromItsDeathAtTheLanding()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66 };
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => Frames());

        models.CurrentTick = 400d;
        models.Instances(drawn, [], seconds: 400 / 66d);

        models.Corpses.Count.ShouldBe(1, "the corpse born inside the skip got a simulation");
        models.Corpses.Roots[corpse.EntityIndex].Z.ShouldBeLessThan(-100f, "stepped from its death at 66 to the landing");
    }

    /// <remarks>
    /// **A worn gib that merges nothing stands at the ragdoll's first element, unturned** (B69): a `C_EconWearableGib` does not
    /// fast-cull, the cache answers nothing, and the base answer is the ragdoll's abs origin, which `RagdollMoved` sets to
    /// `GetRagdollOrigin()` with `vec3_angle` (`c_baseanimating.cpp:4606-4613`). The corpse died at the origin facing yaw 90
    /// and falls for a second; the gib's one bone, `mvm`, rests one unit along X, so it stands one unit along +X from the root.
    /// </remarks>
    [Test]
    public void Instances_AWornGibMatchingNoBone_StandsAtTheRagdollsFirstElement()
    {
        SceneProp corpse = Corpse() with { Pose = new ScenePose { Yaw = 90f } };
        SceneProp gib = new(
            20, "models/workshop/test/gib.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: corpse.EntityIndex,
            BoneMerged: true);
        PropModels.SkinnedModel skeleton = SyntheticSkinnedModel.WithBones("mvm");
        PropModels.ModelFrames worn = Frames() with
        {
            Skinned = skeleton with { Bones = [skeleton.Bones[0] with { Position = (1f, 0f, 0f) }] },
            Ragdoll = null,
        };

        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [corpse, gib];
        models.Add(drawn, path => path == gib.ModelPath ? worn : Frames());

        models.CurrentTick = 66d;
        models.Instances(drawn, [], seconds: 1d);
        models.CurrentTick = 132d;
        List<ModelInstance> instances = [];
        models.Instances(drawn, instances, seconds: 2d);

        Vector3 root = models.Corpses.Roots[corpse.EntityIndex];
        root.Z.ShouldBeLessThan(-1f, "the control: the corpse fell, so its root is not its death spot");

        float[] bone = System.Linq.Enumerable.Single(instances, instance => instance.EntityIndex == gib.EntityIndex).Bones.ShouldNotBeNull()[0];
        bone[3].ShouldBe(root.X + 1f, 1e-3f);
        bone[7].ShouldBe(root.Y, 1e-3f);
        bone[11].ShouldBe(root.Z, 1e-3f);
    }

    [Test]
    public void Instances_ForACorpseDrawnASecondLater_SimulatesTheTicksBetween()
    {
        SceneProp corpse = Corpse();

        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [corpse];

        models.Add(drawn, _ => Frames());

        // **The DEMO's tick, set beside the seconds and not derived from them.** A demo's ticks do
        // not start at zero, so the two are different numbers — see `EntityModelSet.CurrentTick`,
        // which is the property this pair of calls exists to exercise.
        models.CurrentTick = 66d;

        models.Instances(drawn, [], seconds: 1d);

        models.Corpses.Count.ShouldBe(1, "the corpse got a simulation");
        models.Corpses.Steps.ShouldBe(0, "seeded at the tick asked for, so nothing to step yet");

        models.CurrentTick = 132d;

        models.Instances(drawn, [], seconds: 2d);

        models.Corpses.Steps.ShouldBe(66, "one second at the demo's tick rate");
    }

    /// <remarks>
    /// **The engine simulates a ragdoll whether or not the view can see it** (B58) — it belongs to
    /// `physenv`, and visibility governs drawing alone. Advancing only DRAWN corpses made one that
    /// came back into view replay every tick it missed in a single frame: measured on f12 as 135, 151
    /// and 551 ms frames with `corpses` holding all of it.
    ///
    /// **`Culled` is the control.** A corpse the frustum did not actually reject would pass this
    /// against the old wiring too, so the test first proves it was outside the view.
    /// </remarks>
    [Test]
    public void Instances_ForACorpseOutsideTheView_StillSimulatesTheTicksBetween()
    {
        SceneProp corpse = Corpse();

        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [corpse];

        models.Add(drawn, _ => Frames());

        models.CurrentTick = 66d;
        models.Instances(drawn, [], seconds: 1d, frustum: LookingAwayFromTheOrigin());

        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d, frustum: LookingAwayFromTheOrigin());

        models.Culled.ShouldBe(1, "the control: the corpse really was outside the view");
        models.Corpses.Steps.ShouldBe(66, "one second at the demo's tick rate, seen or not");
    }

    /// <remarks>
    /// **A faded corpse leaves the physics world** (owner, 2026-09-19), which is what makes a seek cheap: the rebuild after a
    /// seek replays only the last fifteen seconds of deaths, and a corpse that never left would be carried by every rebuild
    /// after it. `EndFadeOut` → `ClearRagdoll` destroys its constraints and then its objects.
    ///
    /// **The empty moment is the case that matters**, and it is the one an early return hides: a moment carrying no corpses at
    /// all is every corpse having faded, so retiring has to happen before `Advance` decides it has nothing to do.
    ///
    /// The first assertion is the control — without it, a wiring that never put the corpse in the world at all would pass.
    /// </remarks>
    [Test]
    public void Instances_ForACorpseTheMomentStopsCarrying_TakesItOutOfTheWorld()
    {
        SceneProp corpse = Corpse();

        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [corpse];

        models.Add(drawn, _ => Frames());

        models.CurrentTick = 66d;
        models.Instances(drawn, [], seconds: 1d);

        models.Corpses.Count.ShouldBe(1, "the control: it was in the world to begin with");

        int held = models.Corpses.Physics!.Simulation.HeldUnits;
        held.ShouldBeGreaterThan(0, "the control: its bodies really were units in the environment");

        models.CurrentTick = 132d;
        models.Instances([], [], seconds: 2d);

        models.Corpses.Count.ShouldBe(0, "a corpse the moment no longer carries has faded, and a faded corpse leaves");

        // **`Count` alone cannot see this, which is why both are asserted.** It reads the bookkeeping dictionary, and the
        // retire empties that whether or not the ragdoll was torn down — measured: skipping `Destroy()` left this test green.
        // Only the environment's own unit count is evidence that the bodies left the world.
        models.Corpses.Physics.Simulation.HeldUnits
            .ShouldBe(0, "the bodies left the environment, not just the bookkeeping");
    }

    /// <summary>A camera 200 units along +X looking further along it, so the origin is behind.</summary>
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

    /// <remarks>
    /// **The control, and it is the one that matters.** Without it, "simulates corpses" and
    /// "simulates everything it draws" are the same observation — and the second would put every
    /// living player under physics. A prop of any other class must be left alone even though its
    /// model declares the very same ragdoll.
    /// </remarks>
    [Test]
    public void Instances_ForANonCorpseWithTheSameModel_SimulatesNothing()
    {
        EntityModelSet models = Drawn(Corpse() with { ClassName = "CTFPlayer" }, seconds: 1d);

        models.Corpses.Count.ShouldBe(0);
        models.Corpses.Steps.ShouldBe(0);
    }

    /// <remarks>
    /// **The step count comes from the TICK, not from how many frames were drawn.** Drawing the
    /// same moment twice must not advance the simulation, or a corpse would fall at a speed that
    /// tracked the frame rate — plausible at every rate and matching TF2 at none.
    /// </remarks>
    [Test]
    public void Instances_DrawnTwiceAtTheSameMoment_StepsOnlyOnce()
    {
        SceneProp corpse = Corpse();

        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [corpse];

        models.Add(drawn, _ => Frames());

        // Seed, then advance a second so the counter is NON-ZERO before the repeat. Comparing two
        // zeroes would pass against a wiring that never steps at all, which is the exact thing the
        // suite is here to catch.
        models.CurrentTick = 66d;
        models.Instances(drawn, [], seconds: 1d);

        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        int after = models.Corpses.Steps;

        after.ShouldBe(66, "the control: it really had stepped");

        models.Instances(drawn, [], seconds: 2d);

        models.Corpses.Steps.ShouldBe(after, "the same tick asks for no further steps");
    }

    /// <remarks>
    /// **Every corpse is in one environment, as the engine's `physenv` holds them** (D179): two corpses make one world, stepped once
    /// per tick, not two stepped once each.
    /// </remarks>
    [Test]
    public void Instances_TwoCorpses_ShareOneEnvironmentSteppedOncePerTick()
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [Corpse(), Corpse() with { EntityIndex = 10 }];
        models.Add(drawn, _ => Frames());

        models.CurrentTick = 66d;
        models.Instances(drawn, [], seconds: 1d);
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        models.Corpses.Count.ShouldBe(2, "the control: both corpses are simulated");
        models.Corpses.Rebuilds.ShouldBe(1, "one environment, built once");
        models.Corpses.Steps.ShouldBe(66, "stepped once per tick for both, not once per corpse");
    }

    /// <remarks>
    /// **A pass that carries no corpse is not a moment that carries none.** The first-person undrawn pass and the viewmodel pass
    /// call back into `Instances` with their own few props; each advanced the corpse environment with an empty list, which retired
    /// every corpse, and the next frame's world pass rebuilt the world and replayed from the death — measured on gullywash_f9 as
    /// 28 and 47 rebuilds per hundred frames with one corpse, ~220 steps a frame. The engine steps `physenv` once a frame
    /// (`CPhysicsSystem::PhysicsSimulate`) whatever is drawn. So: one tick later is one step, in the world built once.
    /// </remarks>
    [TestCase(EntityModelSet.UndrawnPass)]
    [TestCase(EntityModelSet.ViewmodelPass)]
    public void Instances_AnotherPassWithoutTheCorpse_LeavesItInTheWorld(string pass)
    {
        SceneProp corpse = Corpse() with { FirstTick = 66 };
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => Frames());

        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);
        models.Corpses.Steps.ShouldBe(66, "the control: seeded at its death and stepped to 132");

        models.Instances([], [], seconds: 2d, pass: pass);

        models.CurrentTick = 133d;
        models.Instances(drawn, [], seconds: 133d / 66d);

        models.Corpses.Rebuilds.ShouldBe(1, "the other pass did not take the corpse out of the world");
        models.Corpses.Steps.ShouldBe(67, "one tick later is one step");
    }

    /// <remarks>
    /// **A seek backwards rebuilds the environment and replays it from the earliest death on screen** (D179): a corpse that died at
    /// tick 66, seen at 132 and then at 100, is rebuilt at 66 and stepped the 34 ticks to 100.
    /// </remarks>
    [Test]
    public void Instances_SeekingBackwards_RebuildsAndReplaysFromTheDeath()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66 };
        EntityModelSet models = new() { Geometry = _ => Frames() };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => Frames());

        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);
        models.Corpses.Steps.ShouldBe(66, "the control: seeded at its death and stepped to 132");

        models.CurrentTick = 100d;
        models.Instances(drawn, [], seconds: 100d / 66d);

        models.Corpses.Rebuilds.ShouldBe(2, "the backward seek rebuilt the environment");
        models.Corpses.Steps.ShouldBe(66 + 34, "and replayed it from the death at 66 to 100");
    }

    /// <remarks>
    /// **A gib is a physics prop, thrown and simulated** (B409): `CreateGibsFromList` makes each piece with
    /// `BreakModelCreateSingle`, which gives it a physics object and `AddVelocity( rndVel, angVelocity )`
    /// (`physpropclientside.cpp:787-796`). The owner saw every gib hold in the air where the player died, because nothing put one
    /// into the world. Thrown at 400 in/s along x, it is well along x a second later.
    /// </remarks>
    [Test]
    public void Instances_AGib_IsThrownByItsVelocityAndSimulated()
    {
        SceneProp gib = Corpse() with { ClassName = RagdollProps.GibClassName, FirstTick = 66, Force = (400f, 0f, 0f) };
        EntityModelSet models = new() { Geometry = _ => GibFrames() };
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => GibFrames());

        models.CurrentTick = 66d;
        models.Instances(drawn, [], seconds: 1d);
        models.CurrentTick = 132d;
        List<ModelInstance> instances = [];
        models.Instances(drawn, instances, seconds: 2d);

        models.Corpses.Count.ShouldBe(1, "the gib is in the physics world");
        models.Corpses.Roots[gib.EntityIndex].X.ShouldBeGreaterThan(300f, "thrown 400 in/s along x for a second");

        // **The output: the baked mesh is DRAWN where the physics put it**, as `C_PhysPropClientside`'s origin follows its object.
        instances.ShouldNotBeEmpty("the control: the gib was drawn");
        instances[0].Matrix[12].ShouldBe(models.Corpses.Roots[gib.EntityIndex].X, 1e-3f, "drawn at the simulated origin (row-major, translation last)");
    }

    /// <remarks>
    /// **A server pause steps no corpse** (B880 reviews 13d and 14): `PhysicsSimulate` steps by `gpGlobals->frametime`
    /// (`physics.cpp:435-446`), 0 on the frames that run paused — from the one reading the pause up to the one reading the
    /// unpause (`ClientClock.ServerPausedAt`, the rule every client frame time keeps). Pause read at 100, unpause at 120, so
    /// frames 100-119 are paused, and a step simulating [t − 1, t) is drawn by them for t from 101 through 120 — the ticks
    /// where `ClientTickAt` holds (B880 review 16, item 1). Drawn at 100 and at 120 the gib stands exactly where it stood, 34
    /// steps each (the step reaching 120 is skipped, the one reaching 100 is not); at 140 it has moved on, 54 steps — the
    /// control that the world still runs outside the pause.
    /// </remarks>
    [Test]
    public void Instances_AGibAcrossAServerPause_HoldsItsPlaceExactlyAndStepsOnAfter()
    {
        SceneProp gib = Corpse() with { ClassName = RagdollProps.GibClassName, FirstTick = 66, Force = (400f, 0f, 0f) };
        EntityModelSet models = new() { Geometry = _ => GibFrames() };
        ClientClock clock = new();
        clock.Pause(100, paused: true);
        clock.Pause(120, paused: false);
        models.Corpses.Clock = clock;
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => GibFrames());

        models.CurrentTick = 66d;
        models.Instances(drawn, [], seconds: 1d);
        models.CurrentTick = 100d;
        models.Instances(drawn, [], seconds: 1.5d);
        Vector3 before = models.Corpses.Roots[gib.EntityIndex];
        models.Corpses.Steps.ShouldBe(34, "the step reaching the pause's tick ran unpaused");

        models.CurrentTick = 120d;
        models.Instances(drawn, [], seconds: 1.5d);

        models.Corpses.Roots[gib.EntityIndex].ShouldBe(before, "held through the pause, exactly");
        models.Corpses.Steps.ShouldBe(34, "no step through a paused frame, the one reaching the unpause included");

        models.CurrentTick = 140d;
        models.Instances(drawn, [], seconds: 1.8d);

        models.Corpses.Steps.ShouldBe(54, "the twenty ticks after the pause are stepped");
        models.Corpses.Roots[gib.EntityIndex].X.ShouldBeGreaterThan(before.X, "the control: it moves on after the pause");
    }

    /// <summary>
    /// **A seek past a pause seeds the pose a playthrough did** (B880 review 14, item 2): a corpse dies at 90 and the server
    /// pauses from 100 to 120. Played through, it is seeded on the frame of its death at that frame's curtime; met first
    /// by a seek to 139, the span back to its death is the client's 29 ticks, not the demo's 49, so the death pose is set
    /// up at the same moment — and the seed is a function of that moment alone. The control: the demo's span would put
    /// the seek's seed 20 ticks early.
    /// </summary>
    [Test]
    public void Instances_ACorpseMetBySeekPastAServerPause_IsSeededAtThePlaythroughsMoment()
    {
        double Played(EntityModelSet models, ClientClock clock, params int[] ticks)
        {
            List<SceneProp> drawn = [Corpse() with { FirstTick = 90 }];
            models.Corpses.Clock = clock;
            models.Add(drawn, _ => Frames());

            foreach (int tick in ticks)
            {
                models.CurrentTick = tick;
                models.Instances(drawn, [], seconds: clock.ClientTickAt(tick) * models.IntervalPerTick);
            }

            return models.Corpses.SeedSeconds[9];
        }

        ClientClock clock = PausedClock.From(100, 120);
        EntityModelSet seeking = new() { Geometry = _ => Frames() };
        double playedThrough = Played(new EntityModelSet { Geometry = _ => Frames() }, clock, 90, 99, 119, 139);
        double sought = Played(seeking, clock, 139);

        playedThrough.ShouldBe(90 * (double)seeking.IntervalPerTick);
        BitConverter.DoubleToInt64Bits(sought).ShouldBe(BitConverter.DoubleToInt64Bits(playedThrough), "the same moment, bit for bit");
        seeking.Corpses.Born[9].ShouldBe(90, "the control: the seek did seed it from its death, not where it was met");
    }

    /// <remarks>
    /// **The shadow reads the simulation, not the death pose** (B702, finding 107): a stepped corpse's shadow origin is its root
    /// body where `Advance` carried it, which a second of falling in an empty world has taken well below the death spot at the
    /// origin, with its model's ragdoll radius. The same model on a player is no ragdoll and gets none.
    /// </remarks>
    [Test]
    public void SimulatedShadow_ForASteppedCorpse_IsItsSimulatedRootWithItsModelsRadiusAndNoneForAPlayer()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66 };
        PropModels.ModelFrames frames = Frames() with { RagdollRadius = 40f };
        EntityModelSet models = new() { Geometry = _ => frames };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);

        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        Vector3 root = models.Corpses.Roots[corpse.EntityIndex];
        root.Z.ShouldBeLessThan(-100f, "the control: a second of falling took the root far from the death spot");

        // A falling body is awake every step, so a second is 66 physics updates, none of them asleep.
        models.SimulatedShadow(corpse).ShouldBe(new ProjectedShadows.ShadowPhysics(root, default, 40f, 66));
        models.SimulatedShadow(corpse with { ClassName = "CTFPlayer" }).ShouldBeNull();
    }

    /// <remarks>
    /// A gib's shadow is cast from its placement, origin and angles, and it is no ragdoll (B409, finding 107). Spun about its
    /// own z at 90° a second, so its angles are not the zero a wrong wiring would also give.
    /// </remarks>
    [Test]
    public void SimulatedShadow_ForAThrownGib_IsItsPlacementAndNoRagdoll()
    {
        SceneProp gib = Corpse() with
        {
            ClassName = RagdollProps.GibClassName, FirstTick = 66, Force = (400f, 0f, 0f), RagdollVelocity = (0f, 0f, 90f),
        };
        EntityModelSet models = new() { Geometry = _ => GibFrames() };
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => GibFrames());

        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        (Vector3 origin, (float Pitch, float Yaw, float Roll) angles) = models.Corpses.Placements[gib.EntityIndex];
        origin.X.ShouldBeGreaterThan(300f, "the control: thrown 400 in/s along x for a second");
        angles.ShouldNotBe(default, "the control: the spin turned it");

        models.SimulatedShadow(gib).ShouldBe(new ProjectedShadows.ShadowPhysics(origin, angles, null));
    }

    /// <remarks>
    /// **One physics update a step while the body is on the active list, the last with the exact box, then none** (B702,
    /// finding 107). With no gravity and no blow the corpse is still, so IVP freezes it; vphysics' frozen listener
    /// (`0x1800169c0`) leaves it on the list for that step's walk, where `RagdollIsAsleep` is true and `VPhysicsUpdate` keeps
    /// the exact box (`ragdoll.cpp:194-204`); the next `Simulate` takes it off (`0x180016090`), and no update comes again.
    /// </remarks>
    [Test]
    public void Updates_AfterALiveSeekBackToTheDeathTick_AreNoneForTheReplayedCorpse()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66 };
        PropModels.ModelFrames frames = Frames();
        EntityModelSet models = new() { Geometry = _ => frames };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);

        models.CurrentTick = 100;
        models.Instances(drawn, [], seconds: 100 / 66d);
        models.Corpses.Updates[corpse.EntityIndex].Count.ShouldBe(34, "the control: a falling corpse is updated every step");

        models.CurrentTick = 66;
        models.Instances(drawn, [], seconds: 1d);

        // A replay is a new `CRagdoll`: at its death tick no update has run, so none stands, and the count the shadow is dirtied
        // by changes from the 34 last shown (B702).
        models.Corpses.Updates.ContainsKey(corpse.EntityIndex).ShouldBeFalse();
    }

    [Test]
    public void Updates_ForACorpseIvpFreezes_CountEveryStepThenCarryTheExactBoxThenStop()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66 };
        PropModels.ModelFrames frames = HulledFrames();
        EntityModelSet models = new() { Geometry = _ => frames };
        models.Corpses.CreateWorld = interval => new IvpRagdollWorld(interval, Vector3.Zero, new VphysicsSurfaceProps([]));
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);

        int tick = 66;
        CorpseUpdate? update = null;

        while (tick < 66 + (66 * 30) && update?.AsleepBounds is null)
        {
            tick++;
            models.CurrentTick = tick;
            models.Instances(drawn, [], seconds: tick / 66d);
            update = models.Corpses.Updates[corpse.EntityIndex];
            update.Count.ShouldBe(tick - 66, "one update for every step the body was listed");
        }

        (Vector3 min, Vector3 max) = update!.AsleepBounds!.Value;
        (max - min).Length().ShouldBeGreaterThan(1f, "the control: the hull's box, not the origin alone");

        for (int after = 0; after < 66; after++)
        {
            tick++;
            models.CurrentTick = tick;
            models.Instances(drawn, [], seconds: tick / 66d);
        }

        models.Corpses.Updates[corpse.EntityIndex].ShouldBeSameAs(update, "off the active list, so no update for a second");
        models.SimulatedShadow(corpse)!.Value.AsleepBounds.ShouldBe(update.AsleepBounds);
        models.SimulatedShadow(corpse)!.Value.Updates.ShouldBe(update.Count);
    }

    /// <remarks>
    /// **The blow, then the velocity** (`RagdollCreate` then `RagdollApplyAnimationAsVelocity`, `ragdoll.cpp:115`, `:121`), each held to
    /// 2,000 in/s: 40,000 kg·in/s through ten kilos is held to 2,000, and 300 back leaves 1,700. The other way round the velocity is
    /// swallowed and 2,000 is left.
    /// </remarks>
    [Test]
    public void Instances_ABlowPastTheLimitAgainstTheVelocity_KeepsTheVelocitysShare()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66, Force = (40000f, 0f, 0f), ForceBone = 0, RagdollVelocity = (-300f, 0f, 0f) };
        EntityModelSet models = new() { Geometry = _ => Frames() };
        models.Corpses.CreateWorld = interval => new IvpRagdollWorld(interval, Vector3.Zero, new VphysicsSurfaceProps([]));
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => Frames());

        float before = 0f;
        float now = 0f;

        for (int tick = 66; tick <= 66 + 11; tick++)
        {
            models.CurrentTick = tick;
            models.Instances(drawn, [], seconds: tick / 66d);
            (before, now) = (now, models.Corpses.Roots[corpse.EntityIndex].X);
        }

        ((now - before) * 66f).ShouldBe(1700f, 40f, "a little is lost to the air");
    }

    [Test]
    public void Blows_ForALaterCorpseOnTheSameIndexWithNoBlow_ForgetTheEarlierOnes()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66, Force = (4000f, 0f, 0f), ForceBone = 0 };
        EntityModelSet models = new() { Geometry = _ => Frames() };
        models.Corpses.CreateWorld = interval => new IvpRagdollWorld(interval, Vector3.Zero, new VphysicsSurfaceProps([]));
        models.Add([corpse], _ => Frames());

        models.CurrentTick = 67;
        models.Instances([corpse], [], seconds: 67 / 66d);
        models.Corpses.Blows.ShouldContainKey(corpse.EntityIndex, "the control");

        models.CurrentTick = 71;
        models.Instances([corpse with { FirstTick = 70, Force = null }], [], seconds: 71 / 66d);

        models.Corpses.Born[corpse.EntityIndex].ShouldBe(70);
        models.Corpses.Blows.ShouldNotContainKey(corpse.EntityIndex);
    }

    /// <remarks>
    /// **Bounds first, then the settle check, in the one update** (`ragdoll.cpp:194-218`). A corpse drifting thirty inches a second
    /// moves less than an inch a step, so `CheckSettleStationaryRagdoll` forces it to sleep five seconds after its death — and
    /// IVP, which sees it move, never froze it. The update that slept it had already set the cube, and the next `Simulate` takes it
    /// off the active list (`vphysics.dll` `0x180016090`), so the cube stands: no asleep box, and no update after.
    /// </remarks>
    [Test]
    public void Updates_ForACorpseTheSettleCheckSleeps_KeepTheCubeAndStop()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66, RagdollVelocity = (30f, 0f, 0f) };
        PropModels.ModelFrames frames = HulledFrames();
        EntityModelSet models = new() { Geometry = _ => frames };
        models.Corpses.CreateWorld = interval => new IvpRagdollWorld(interval, Vector3.Zero, new VphysicsSurfaceProps([]));
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);

        int tick = 66;
        int last = 0;

        while (tick < 66 + (66 * 8))
        {
            tick++;
            models.CurrentTick = tick;
            models.Instances(drawn, [], seconds: tick / 66d);
            CorpseUpdate update = models.Corpses.Updates[corpse.EntityIndex];
            update.AsleepBounds.ShouldBeNull($"tick {tick}: never found asleep by an update");

            if (update.Count == last)
            {
                break;
            }

            last = update.Count;
        }

        last.ShouldBe(66 * 5, "updated every step until the settle check slept it, five seconds after its death");
        models.Corpses.Roots[corpse.EntityIndex].X.ShouldBeGreaterThan(1f, "the control: it drifted");
    }

    /// <remarks>
    /// **The corpse's render and cull bounds are its ragdoll's** — `C_BaseAnimating::GetRenderBounds` answers
    /// `GetRagdollBounds` for a ragdoll and scales it (`c_baseanimating.cpp:4535-4538`, `:4571-4574`), placed at
    /// `GetRenderOrigin`, the ragdoll's origin, with `vec3_angle` (`:4581-4604`) — the box its shadow reads. A falling corpse is
    /// never asleep, so it is the ±40 cube, ×2 for its model scale, about its root; the model's own ±30 box at the death spot is
    /// the wrong answer.
    /// </remarks>
    [Test]
    public void RenderBounds_ForASteppedCorpse_AreItsRagdollCubeScaledAboutItsRoot()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66, Pose = new ScenePose { Scale = 2f, Yaw = 30f } };
        PropModels.ModelFrames frames = Frames() with { RagdollRadius = 40f };
        EntityModelSet models = new() { Geometry = _ => frames };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);
        Vector3 root = models.Corpses.Roots[corpse.EntityIndex];
        root.Z.ShouldBeLessThan(-100f, "the control: it fell from the death spot");

        models.RenderBounds(corpse).ShouldBe((new Vector3(-80f), new Vector3(80f)));
        models.RenderBoundsWorldspace(corpse).ShouldBe((root - new Vector3(80f), root + new Vector3(80f)));
    }

    /// <remarks>Once an update found it asleep, the render bounds are the asleep box the shadow reads, about the root.</remarks>
    [Test]
    public void RenderBoundsWorldspace_ForACorpseIvpFroze_IsItsAsleepBoxAboutItsRoot()
    {
        SceneProp corpse = Corpse() with { FirstTick = 66 };
        PropModels.ModelFrames frames = HulledFrames();
        EntityModelSet models = new() { Geometry = _ => frames };
        models.Corpses.CreateWorld = interval => new IvpRagdollWorld(interval, Vector3.Zero, new VphysicsSurfaceProps([]));
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);

        for (int tick = 67; tick < 66 + (66 * 30) && models.Corpses.Updates.GetValueOrDefault(corpse.EntityIndex)?.AsleepBounds is null; tick++)
        {
            models.CurrentTick = tick;
            models.Instances(drawn, [], seconds: tick / 66d);
        }

        (Vector3 min, Vector3 max) = models.Corpses.Updates[corpse.EntityIndex].AsleepBounds!.Value;
        Vector3 root = models.Corpses.Roots[corpse.EntityIndex];

        models.RenderBoundsWorldspace(corpse).ShouldBe((root + min, root + max));
    }

    /// <summary><see cref="Frames"/> with a hull on its one body, so the exact box has extent.</summary>
    private static PropModels.ModelFrames HulledFrames()
    {
        PropModels.ModelFrames frames = Frames();
        PhysicsModel physics = PhysicsModel.From(
            [new PhysicsSolid(0, "bip_pelvis", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f)],
            [],
            1,
            checksum: 0,
            collisionRules: null,
            hulls: [[Tetrahedron()]],
            massProperties: [new PhysicsMassProperties(Vector3.Zero, Vector3.One / (IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre))]);

        return frames with { Ragdoll = RagdollBody.Build(physics, frames.Skinned!.Bones)! };
    }

    /// <remarks>
    /// **A gib is culled where its physics object is** (B702, finding 107). `C_PhysPropClientside` is a `C_BaseAnimating` with no
    /// `GetRenderOrigin` override, so its render origin and angles are its entity's, which follow the physics object (B409), and
    /// `CalcRenderableWorldSpaceAABB` places its render bounds there (`clientleafsystem.cpp:342`). Thrown 400 in/s for a second,
    /// it stands more than 300 units from its spawn at the origin; its ±30 box is centred on its placement, turned by its angles.
    /// </remarks>
    [Test]
    public void RenderBoundsWorldspace_ForAThrownGib_IsCentredOnItsPhysicsPlacement()
    {
        SceneProp gib = Corpse() with
        {
            ClassName = RagdollProps.GibClassName, FirstTick = 66, Force = (400f, 0f, 0f), RagdollVelocity = (0f, 0f, 90f),
        };
        EntityModelSet models = new() { Geometry = _ => GibFrames() };
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => GibFrames());
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);
        (Vector3 origin, _) = models.Corpses.Placements[gib.EntityIndex];
        origin.X.ShouldBeGreaterThan(300f, "the control: far from the spawn pose at the origin");

        (Vector3 min, Vector3 max) = models.RenderBoundsWorldspace(gib);

        Vector3 centre = (min + max) * 0.5f;
        centre.X.ShouldBe(origin.X, 1e-3f);
        centre.Y.ShouldBe(origin.Y, 1e-3f);
        centre.Z.ShouldBe(origin.Z, 1e-3f);
        (max - min).X.ShouldBeGreaterThan(60f, "the control: the model's box, turned by the spin, not a point");
    }

    /// <remarks>
    /// **A gib's mass centre is its placement plus its body's mass centre turned by it** (B746): <c>GetMassCenterLocalSpace()</c>
    /// through <c>CollisionToWorldSpace</c>, what <c>GetObserverCamOrigin</c> stands on (<c>c_tf_player.cpp:6826-6829</c>). Not
    /// spun, so the turn is none and the expectation is the sum; the hull's mass centre is off its origin, so a missing
    /// offset fails.
    /// </remarks>
    [Test]
    public void MassCentres_ForAFallingGib_IsItsPlacementPlusItsBodysMassCentre()
    {
        PropModels.ModelFrames frames = GibFrames(new Vector3(0.1f, 0f, 0f));
        SceneProp gib = Corpse() with { ClassName = RagdollProps.GibClassName, FirstTick = 66 };
        EntityModelSet models = new() { Geometry = _ => frames };
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => frames);
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        Vector3 offset = frames.Ragdoll!.Elements[0].MassCenter;
        offset.Length().ShouldBeGreaterThan(1f, "the control: the hull's mass centre is off its origin");

        (Vector3 origin, (float Pitch, float Yaw, float Roll) angles) = models.Corpses.Placements[gib.EntityIndex];
        angles.ShouldBe(default, "the control: nothing turned it");

        Vector3 centre = models.Corpses.MassCentres[gib.EntityIndex];
        centre.X.ShouldBe(origin.X + offset.X, 1e-3f);
        centre.Y.ShouldBe(origin.Y + offset.Y, 1e-3f);
        centre.Z.ShouldBe(origin.Z + offset.Z, 1e-3f);
    }

    /// <remarks>
    /// **A decapitated body is seeded with its head on** (B746): the engine seeds from the player's own bones
    /// (<c>GetRagdollInitBoneArrays</c>), which no decapitation touched, and <c>BuildDecapitatedTransformations</c> runs only
    /// under <c>!m_bBaseTransform</c> (<c>c_tf_player.cpp:8836</c>). A body whose one solid is its head, turned so the seed's
    /// orientation matters, falls exactly as the same body with the head kept.
    /// </remarks>
    [Test]
    public void Roots_ForADecapitatedBody_AreTheSameBodysWithItsHeadOn()
    {
        Vector3 Root(bool decapitated)
        {
            PropModels.ModelFrames frames = HeadFrames();
            SceneProp corpse = Corpse() with
            {
                FirstTick = 66, Pose = new ScenePose { Yaw = 40f, Decapitated = decapitated }, RagdollVelocity = (0f, 30f, 0f),
            };
            EntityModelSet models = new() { Geometry = _ => frames };
            List<SceneProp> drawn = [corpse];
            models.Add(drawn, _ => frames);
            models.CurrentTick = 132d;
            models.Instances(drawn, [], seconds: 2d);

            return models.Corpses.Roots[corpse.EntityIndex];
        }

        Vector3 kept = Root(decapitated: false);
        kept.Z.ShouldBeLessThan(-100f, "the control: a second of falling");

        Root(decapitated: true).ShouldBe(kept);
    }

    /// <remarks>
    /// **The drawn head of a decapitated body is scaled to nothing** (B746): <c>BuildDecapitatedTransformations</c> runs in
    /// the ragdoll's own <c>BuildTransformations</c> after the physics drove the bones (<c>c_tf_player.cpp:8829-8840</c>),
    /// so what is skinned has no head. The same body undecapitated is the control.
    /// </remarks>
    [TestCase(true, 0f, TestName = "SkinningOf_ADecapitatedBody_DrawsItsHeadScaledToNothing")]
    [TestCase(false, 1f, TestName = "SkinningOf_AnOrdinaryBody_DrawsItsHead")]
    public void SkinningOf_ABody_DrawsTheHeadAsItsDecapitationSays(bool decapitated, float basis)
    {
        PropModels.ModelFrames frames = HeadFrames();
        SceneProp corpse = Corpse() with { FirstTick = 66, Pose = new ScenePose { Decapitated = decapitated } };
        EntityModelSet models = new() { Geometry = _ => frames };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        float[] head = models.SkinningOf(corpse.EntityIndex).ShouldNotBeNull().Item2[0];
        new Vector3(head[0], head[4], head[8]).Length().ShouldBe(basis, 1e-4f);
    }

    /// <remarks>
    /// **A guitar-smashed Spy's body is drawn without its cigarette** (B762): <c>BuildNeckScaleTransformations</c> runs in the
    /// ragdoll's <c>BuildTransformations</c> after the physics (<c>c_tf_player.cpp:8842-8846</c>) and scales a Spy's
    /// <c>prp_cig</c> to nothing (<c>:8581-8589</c>). The same body not smashed is the control.
    /// </remarks>
    [TestCase(8, 0f, TestName = "SkinningOf_AGuitarSmashedSpy_DrawsNoCigarette")]
    [TestCase(null, 1f, TestName = "SkinningOf_AnOrdinarySpy_DrawsHisCigarette")]
    public void SkinningOf_ABody_DrawsTheNeckAsItsHeadSmashSays(int? headSmashClass, float basis)
    {
        PropModels.ModelFrames frames = HeadFrames("bip_neck", "prp_cig");
        SceneProp corpse = Corpse() with { FirstTick = 66, Pose = new ScenePose { HeadSmashClass = headSmashClass } };
        EntityModelSet models = new() { Geometry = _ => frames };
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, _ => frames);
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        float[] cigarette = models.SkinningOf(corpse.EntityIndex).ShouldNotBeNull().Item2[2];
        new Vector3(cigarette[0], cigarette[4], cigarette[8]).Length().ShouldBe(basis, 1e-4f);
    }

    /// <remarks>
    /// **A decapitated body's `head` attachment is where the head was** (B762): <c>C_TFRagdoll::GetAttachment</c> answers it
    /// from <c>m_mHeadAttachment</c>, read with the head left on (<c>c_tf_player.cpp:1321-1333</c>, <c>:1380-1386</c>), so it
    /// sits ten up the head, as on the same body undecapitated. Another attachment on the head is read off the zeroed bone,
    /// its offset scaled away to the bone's own origin: the control.
    /// </remarks>
    [Test]
    public void AttachmentPosition_ADecapitatedBodysHead_IsWhereTheHeadWas()
    {
        (float X, float Y, float Z) Asked(bool decapitated, string name)
        {
            PropModels.ModelFrames frames = HeadFrames() with
            {
                Attachments =
                [
                    new StudioAttachment("head", 0u, 0, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 10f]),
                    new StudioAttachment("eyes", 0u, 0, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 10f]),
                ],
            };
            SceneProp corpse = Corpse() with { FirstTick = 66, Pose = new ScenePose { Decapitated = decapitated } };
            EntityModelSet models = new() { Geometry = _ => frames };
            List<SceneProp> drawn = [corpse];
            models.Add(drawn, _ => frames);
            models.CurrentTick = 132d;
            models.Instances(drawn, [], seconds: 2d);

            return models.AttachmentPosition(corpse.EntityIndex, name).ShouldNotBeNull();
        }

        (float X, float Y, float Z) whole = Asked(decapitated: false, "head");
        (float X, float Y, float Z) eyes = Asked(decapitated: true, "eyes");

        Vector3 Of((float X, float Y, float Z) at) => new(at.X, at.Y, at.Z);

        Vector3.Distance(Of(Asked(decapitated: true, "head")), Of(whole)).ShouldBeLessThan(1e-3f);
        Vector3.Distance(Of(eyes), Of(whole)).ShouldBe(10f, 1e-3f, "the control: the zeroed bone's own origin");
    }

    /// <summary>A body whose one solid is on its head, with a hull, so its orientation turns how it lands.</summary>
    /// <param name="more">Further bones, children of the head.</param>
    private static PropModels.ModelFrames HeadFrames(params string[] more)
    {
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones(["bip_head", .. more]);
        PhysicsModel physics = PhysicsModel.From(
            [new PhysicsSolid(0, "bip_head", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f)],
            [],
            1,
            checksum: 0,
            collisionRules: null,
            hulls: [[Tetrahedron()]],
            massProperties: [new PhysicsMassProperties(new Vector3(0.05f, 0f, 0f), Vector3.One / (IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre))]);

        return Frames() with { Skinned = model, Ragdoll = RagdollBody.Build(physics, model.Bones)! };
    }

    /// <remarks>
    /// **A gib shown again from the record is placed again** (B746 review): a seek into the record, a tick without the
    /// gib, then the same tick again hands back the same recorded array. Skipped as unchanged, it would leave the gib
    /// drawn with no placement or mass centre.
    /// </remarks>
    [Test]
    public void MassCentres_ForAGibShownAgainFromTheRecord_AreBack()
    {
        PropModels.ModelFrames frames = GibFrames();
        SceneProp gib = Corpse() with { ClassName = RagdollProps.GibClassName, FirstTick = 66 };
        CorpseRecord record = new([new RecordedCorpse(gib, 132)]);
        record.Run(_ => frames, createWorld: null, surfaces: new([]), intervalPerTick: 1f / 66f, System.Threading.CancellationToken.None);
        EntityModelSet models = new() { Geometry = _ => frames };
        models.Corpses.Record = record;
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => frames);

        models.CurrentTick = 100;
        models.Instances(drawn, [], seconds: 100 / 66d);
        Vector3 shown = models.Corpses.MassCentres[gib.EntityIndex];
        models.Corpses.Steps.ShouldBe(0, "the control: the record answered");

        models.CurrentTick = 101;
        models.Instances([], [], seconds: 101 / 66d);
        models.Corpses.MassCentres.ShouldNotContainKey(gib.EntityIndex, "the control: gone with the gib");

        models.CurrentTick = 100;
        models.Instances(drawn, [], seconds: 100 / 66d);

        models.Corpses.MassCentres[gib.EntityIndex].ShouldBe(shown);
        models.Corpses.Placements.ShouldContainKey(gib.EntityIndex);
    }

    /// <remarks>
    /// **The mass centre turns with the gib** (B746 review): spun, its placement's angles are not zero, and the centre is
    /// the placement plus the body's offset turned by those angles. The turn here is the angles' own matrix
    /// (<c>AngleMatrix</c>), a route apart from the quaternion the code turns by.
    /// </remarks>
    [Test]
    public void MassCentres_ForASpunGib_TurnTheOffsetByItsPlacement()
    {
        PropModels.ModelFrames frames = GibFrames(new Vector3(0.1f, 0f, 0f));
        SceneProp gib = Corpse() with { ClassName = RagdollProps.GibClassName, FirstTick = 66, RagdollVelocity = (0f, 0f, 90f) };
        EntityModelSet models = new() { Geometry = _ => frames };
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => frames);
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);

        (Vector3 origin, (float Pitch, float Yaw, float Roll) angles) = models.Corpses.Placements[gib.EntityIndex];
        MathF.Abs(angles.Yaw).ShouldBeGreaterThan(10f, "the control: the spin turned it");

        Vector3 turned = AngleMatrix(angles, frames.Ragdoll!.Elements[0].MassCenter);

        Vector3 centre = models.Corpses.MassCentres[gib.EntityIndex];
        centre.X.ShouldBe(origin.X + turned.X, 1e-3f);
        centre.Y.ShouldBe(origin.Y + turned.Y, 1e-3f);
        centre.Z.ShouldBe(origin.Z + turned.Z, 1e-3f);
    }

    /// <summary><c>AngleMatrix</c> (<c>mathlib_base.cpp</c>), applied to a vector: Valve's own angles-to-basis formula.</summary>
    private static Vector3 AngleMatrix((float Pitch, float Yaw, float Roll) angles, Vector3 v)
    {
        (float sp, float cp) = MathF.SinCos(angles.Pitch * MathF.PI / 180f);
        (float sy, float cy) = MathF.SinCos(angles.Yaw * MathF.PI / 180f);
        (float sr, float cr) = MathF.SinCos(angles.Roll * MathF.PI / 180f);

        return new Vector3(
            (cp * cy * v.X) + (((sp * sr * cy) - (cr * sy)) * v.Y) + (((sp * cr * cy) + (sr * sy)) * v.Z),
            (cp * sy * v.X) + (((sp * sr * sy) + (cr * cy)) * v.Y) + (((sp * cr * sy) - (sr * cy)) * v.Z),
            (-sp * v.X) + (sr * cp * v.Y) + (cr * cp * v.Z));
    }

    /// <remarks>**A faded gib's handle is null** (B746): once the moment no longer carries it, its mass centre is gone.</remarks>
    [Test]
    public void MassCentres_AfterTheGibLeavesTheMoment_ForgetsIt()
    {
        SceneProp gib = Corpse() with { ClassName = RagdollProps.GibClassName, FirstTick = 66 };
        EntityModelSet models = new() { Geometry = _ => GibFrames() };
        List<SceneProp> drawn = [gib];
        models.Add(drawn, _ => GibFrames());
        models.CurrentTick = 132d;
        models.Instances(drawn, [], seconds: 2d);
        models.Corpses.MassCentres.ShouldContainKey(gib.EntityIndex, "the control: simulated while carried");

        models.CurrentTick = 133d;
        models.Instances([], [], seconds: 2.015d);

        models.Corpses.MassCentres.ShouldNotContainKey(gib.EntityIndex);
    }

    /// <remarks>
    /// **A decapitated head rolls less** (B746): <c>CreatePlayerGibs</c> multiplies its rotational damping by six "so it
    /// doesn't roll so much" (<c>c_tf_player.cpp:7492-7499</c>). So a head whose <c>.phy</c> says 0.5 turns exactly as a
    /// piece whose <c>.phy</c> says 3, and the head's own piece at 0.5 is the control that the damping matters (47.5°
    /// against 18.2°, measured). Slow enough that neither yaw wraps.
    /// </remarks>
    [Test]
    public void Placements_ForASpunHead_TurnAsAPieceWithSixTimesItsDamping()
    {
        float Turned(string className, float rotationDamping)
        {
            SceneProp gib = Corpse() with
            {
                ClassName = className, FirstTick = 66, RagdollVelocity = (0f, 0f, 60f),
            };
            PropModels.ModelFrames frames = GibFrames(rotationDamping: rotationDamping);
            EntityModelSet models = new() { Geometry = _ => frames };
            List<SceneProp> drawn = [gib];
            models.Add(drawn, _ => frames);
            models.CurrentTick = 132d;
            models.Instances(drawn, [], seconds: 2d);

            return models.Corpses.Placements[gib.EntityIndex].Angles.Yaw;
        }

        float head = Turned(RagdollProps.HeadGibClassName, 0.5f);

        MathF.Abs(Turned(RagdollProps.GibClassName, 0.5f) - head).ShouldBeGreaterThan(10f, "the control: the damping matters");
        head.ShouldBe(Turned(RagdollProps.GibClassName, 3f));
    }

    /// <summary>A gib's frames as a real gib model loads: BAKED, no skeleton, one prop body from its <c>.phy</c>.</summary>
    /// <remarks>Measured on `cp_process_f12`: every `soldiergib00N.mdl` loads with a prop body and <c>Skinned</c> null.</remarks>
    private static PropModels.ModelFrames GibFrames(Vector3 massCenter = default, float rotationDamping = 0f) =>
        Frames() with { Skinned = null, Ragdoll = RagdollBody.BuildProp(GibPhysics(massCenter, rotationDamping))! };

    /// <summary>A single-solid prop with one hull, as every gib's <c>.phy</c> is; its mass centre in IVP metres.</summary>
    private static PhysicsModel GibPhysics(Vector3 massCenter, float rotationDamping) =>
        PhysicsModel.From(
            [new PhysicsSolid(0, "gib_reference", "", "flesh", 5f, 1f, 0f, rotationDamping, 10f, 0f)],
            [],
            1,
            checksum: 0,
            collisionRules: null,
            hulls: [[Tetrahedron()]],
            massProperties: [new PhysicsMassProperties(massCenter, Vector3.One / (IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre))]);

    /// <summary>A tenth-of-a-metre tetrahedron, in IVP metres.</summary>
    private static PhysicsLedge Tetrahedron() =>
        new(
            [new Vector3(0f, 0f, 0f), new Vector3(0.1f, 0f, 0f), new Vector3(0f, 0.1f, 0f), new Vector3(0f, 0f, 0.1f)],
            [(0, 1, 2), (0, 3, 1), (0, 2, 3), (1, 3, 2)],
            [(0, 0, 0), (0, 0, 0), (0, 0, 0), (0, 0, 0)],
            [0, 0, 0, 0],
            [0, 0, 0, 0],
            Vector3.Zero,
            0.1f);

    /// <summary>Builds a scene with the one prop and draws it once.</summary>
    private static EntityModelSet Drawn(SceneProp prop, double seconds)
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [prop];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: seconds);

        return models;
    }

    internal static SceneProp Corpse() => CorpseFixture.Corpse();

    internal static PropModels.ModelFrames Frames() => CorpseFixture.Frames();
}
