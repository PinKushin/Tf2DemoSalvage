using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Scene.Tests.CorpseFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The dead in the client's physics (<see cref="ClientCorpses"/>), and that what is drawn is what it has of them (B58, D146, B1037).
/// </summary>
/// <remarks>
/// **Synthetic** (D38), on a <see cref="CorpseStage"/>: a body made at a tick is simulated in that tick's frame, `OnDataChanged` before
/// `PhysicsSimulate` (`cdll_client_int.cpp:2194-2208`), so a corpse of tick 66 has had 67 updates by the frame of 132.
/// </remarks>
public sealed class CorpsePhysicsConformanceTests
{
    private const int Death = 66;

    /// <summary>The frame a second after the death.</summary>
    private const int Later = Death + 66;

    private static CorpseStage Stage(SceneProp corpse, PropModels.ModelFrames? frames = null) =>
        new(_ => frames ?? CorpseFixture.Frames(), corpse with { FirstTick = Death });

    private static SceneProp Gib((float X, float Y, float Z)? thrown = null, (float X, float Y, float Z)? spin = null) =>
        CorpseFixture.Corpse() with { ClassName = RagdollProps.GibClassName, Force = thrown, RagdollVelocity = spin };

    [Test]
    public void Show_ACorpseASecondOn_HasFallenAndIsDrawnWhereItsPhysicsIs()
    {
        CorpseStage stage = Stage(CorpseFixture.Corpse());

        List<ModelInstance> drawn = stage.Show(Later);

        stage.Physics.Steps.ShouldBe(67);
        Vector3 root = stage.Models.Corpses.Roots[9];
        root.ShouldBe(stage.Body.Ragdoll!.State()[0].Position);
        root.Z.ShouldBeLessThan(-300f);
        float[] bone = drawn.ShouldHaveSingleItem().Bones.ShouldNotBeNull()[0];
        new Vector3(bone[3], bone[7], bone[11]).ShouldBe(root, "the drawn bone, not the pose it died in");
    }

    /// <summary>
    /// What the cost line reads of the physics is what each pose found done since the last: a rewind, whose client has done less, adds none, and the
    /// frames after it count from there.
    /// </summary>
    [Test]
    public void Counters_AcrossARewind_CountTheStepsDoneSinceEachPose()
    {
        CorpseStage stage = Stage(CorpseFixture.Corpse());

        stage.Show(Later);
        (stage.Models.Counters.CorpseSteps, stage.Models.Counters.CorpsesHeld).ShouldBe((67, 1));
        stage.Models.Counters.Corpses.ShouldBe(stage.Physics.SteppingTicks);

        stage.Show(Death + 9);
        stage.Models.Counters.CorpseSteps.ShouldBe(67);
        stage.Show(Death + 14);
        stage.Models.Counters.CorpseSteps.ShouldBe(67 + 5);
    }

    /// <remarks>
    /// **The engine simulates a ragdoll whether or not the view can see it** (B58): visibility governs drawing alone. The control is the cull.
    /// </remarks>
    [Test]
    public void Show_ACorpseOutsideTheView_IsWhereItWouldBeInIt()
    {
        CorpseStage seen = Stage(CorpseFixture.Corpse());
        seen.Show(Later);
        CorpseStage unseen = Stage(CorpseFixture.Corpse());

        unseen.Show(Later, LookingAwayFromTheOrigin());

        unseen.Models.Culled.ShouldBe(1, "the control: the corpse really was outside the view");
        unseen.Models.Corpses.Roots[9].ShouldBe(seen.Models.Corpses.Roots[9]);
    }

    /// <summary>
    /// One that flies into a view that cannot see where it began is drawn there (B1219): its box is filed again as it moves (`InvalidatePhysicsRecursive`
    /// marks its render handle, `baseentity_shared.cpp:1439`), though the prop it is drawn as is the same throughout.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Show_ABodyThatFliesIntoTheView_IsCollatedWhereItIs(bool gib)
    {
        SceneProp body = (gib ? Gib(thrown: (400f, 0f, 0f)) : CorpseFixture.Corpse() with { RagdollVelocity = (400f, 0f, 0f) }) with { FirstTick = Death };
        CorpseStage stage = new(_ => gib ? GibFrames() : CorpseFixture.Frames(), body) { Weightless = true };

        stage.Show(Death + 1, LookingAwayFromTheOrigin()).ShouldBeEmpty("the control: it begins behind the camera");
        List<ModelInstance> drawn = stage.Show(Later, LookingAwayFromTheOrigin());

        stage.Models.Corpses.Roots[9].X.ShouldBeGreaterThan(300f, "the control: it is before the camera now");
        drawn.ShouldHaveSingleItem();
    }

    /// <summary>
    /// One at rest is not filed again (B1219): its place and box change on a `CRagdoll::VPhysicsUpdate` alone (`ragdoll.cpp:189-225`), which an object
    /// asleep has none of.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Show_ABodyAtRest_IsNotFiledAgain(bool gib)
    {
        SceneProp body = (gib ? Gib() : CorpseFixture.Corpse()) with { FirstTick = Death };
        CorpseStage falling = new(_ => gib ? GibFrames() : CorpseFixture.Frames(), body);
        CorpseStage resting = new(_ => gib ? GibFrames() : CorpseFixture.Frames(), body) { Weightless = true };
        falling.Show(Later);
        resting.Show(Later * 4);
        resting.Body.Ragdoll!.AnyAwake.ShouldBeFalse("the control: it is asleep");
        (int Falling, int Resting) before = (falling.Models.Relinked, resting.Models.Relinked);

        falling.Show(Later + 1);
        resting.Show((Later * 4) + 1);

        (falling.Models.Relinked - before.Falling, resting.Models.Relinked - before.Resting).ShouldBe((1, 0));
    }

    /// <remarks>
    /// **What is gone leaves the environment**, `ClearRagdoll` destroying its constraints and then its objects; the bookkeeping alone does not say so,
    /// which is why the environment's own units are asked.
    /// </remarks>
    [Test]
    public void Show_AfterACorpseIsGone_HoldsNothingOfIt()
    {
        CorpseStage stage = Stage(CorpseFixture.Corpse());
        stage.Show(Later);
        stage.HeldUnits.ShouldBeGreaterThan(0, "the control: its bodies were units in the environment");

        stage.Drawn = [];
        stage.Show(Later + 1);

        stage.Physics.Corpses.Count.ShouldBe(0);
        stage.HeldUnits.ShouldBe(0);
        stage.Models.Corpses.Roots.ShouldBeEmpty();
    }

    /// <remarks>
    /// **A worn gib that merges nothing stands at the ragdoll's first element, unturned** (B69): a `C_EconWearableGib` does not
    /// fast-cull, the cache answers nothing, and the base answer is the ragdoll's abs origin, which `RagdollMoved` sets to
    /// `GetRagdollOrigin()` with `vec3_angle` (`c_baseanimating.cpp:4606-4613`). The corpse died at the origin facing yaw 90
    /// and falls for a second; the gib's one bone, `mvm`, rests one unit along X, so it stands one unit along +X from the root.
    /// </remarks>
    [Test]
    public void Show_AWornGibMatchingNoBone_StandsAtTheRagdollsFirstElement()
    {
        SceneProp corpse = CorpseFixture.Corpse() with { FirstTick = Death, Pose = new ScenePose { Yaw = 90f } };
        SceneProp worn = new(
            20, "models/workshop/test/gib.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: corpse.EntityIndex, BoneMerged: true, FirstTick: Death);
        PropModels.SkinnedModel skeleton = SyntheticSkinnedModel.WithBones("mvm");
        PropModels.ModelFrames gib = CorpseFixture.Frames() with
        {
            Skinned = skeleton with { Bones = [skeleton.Bones[0] with { Position = (1f, 0f, 0f) }] },
            Ragdoll = null,
        };
        CorpseStage stage = new(path => path == worn.ModelPath ? gib : CorpseFixture.Frames(), corpse, worn);

        List<ModelInstance> drawn = stage.Show(Later);

        Vector3 root = stage.Models.Corpses.Roots[corpse.EntityIndex];
        root.Z.ShouldBeLessThan(-1f, "the control: the corpse fell, so its root is not its death spot");
        float[] bone = drawn.Single(instance => instance.EntityIndex == worn.EntityIndex).Bones.ShouldNotBeNull()[0];
        bone[3].ShouldBe(root.X + 1f, 1e-3f);
        bone[7].ShouldBe(root.Y, 1e-3f);
        bone[11].ShouldBe(root.Z, 1e-3f);
    }

    /// <summary>A camera 200 units along +X looking further along it, so the origin is behind.</summary>
    private static ViewFrustum LookingAwayFromTheOrigin() =>
        ViewFrustum.PerspectiveFromAspect(
            origin: (200f, 0f, 0f), forward: (1f, 0f, 0f), right: (0f, -1f, 0f), up: (0f, 0f, 1f), nearZ: 7f, farZ: 1000f, fovX: 90f, aspect: 1f);

    /// <remarks>
    /// **A gib is a physics prop, thrown and simulated** (B409): `CreateGibsFromList` makes each piece with `BreakModelCreateSingle`, which gives it a
    /// physics object and `AddVelocity( rndVel, angVelocity )` (`physpropclientside.cpp:787-796`). Its baked mesh is drawn where the physics put it,
    /// as `C_PhysPropClientside`'s origin follows its object.
    /// </remarks>
    [Test]
    public void Show_AGib_IsThrownByItsVelocityAndDrawnThere()
    {
        CorpseStage stage = Stage(Gib(thrown: (400f, 0f, 0f)), GibFrames());

        List<ModelInstance> drawn = stage.Show(Later);

        stage.Models.Corpses.Roots[9].X.ShouldBeGreaterThan(300f, "thrown 400 in/s along x for a second");
        drawn.ShouldHaveSingleItem().Matrix[12].ShouldBe(stage.Models.Corpses.Roots[9].X, 1e-3f, "row-major, translation last");
    }

    /// <remarks>
    /// `UpdateControlPoint` asks a gib's `bloodpoint` where the gib is (`particle_property.cpp:599-630`), its origin and angles its physics object's:
    /// a trail that asked where it was thrown from hung there (B1026).
    /// </remarks>
    [Test]
    public void AttachmentPoint_OnAThrownGib_IsWhereItsPhysicsObjectIs()
    {
        PropModels.ModelFrames bleeding = GibFrames() with
        {
            Skinned = null,
            BakedBones = [[1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f]],
            Attachments = [new StudioAttachment("bloodpoint", 0, 0, new float[] { 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f })],
        };
        CorpseStage stage = Stage(Gib(thrown: (400f, 0f, 0f), spin: (0f, 0f, 90f)), bleeding);

        stage.Show(Later);

        (Vector3 origin, _) = stage.Models.Corpses.Placements[9];
        origin.X.ShouldBeGreaterThan(300f, "the control: thrown 400 in/s along x for a second");
        ParticleControlPoint point = stage.Models.AttachmentPoint(9, 1).ShouldNotBeNull();
        Vector3.Distance(point.At, origin).ShouldBeLessThan(1e-2f);
        MathF.Abs(point.Forward.X).ShouldBeLessThan(0.999f, "the control: the spin turned it");
    }

    /// <remarks>
    /// **A piece leaves the environment the first frame it is no longer drawn** (`C_PhysPropClientside::ClientThink`, `physpropclientside.cpp:412-415`):
    /// its ten-second `fadetime` and one second's fade are 733.3 ticks of the client's clock, which a server pause from 200 to 300 holds. Kept past
    /// it, it would be there for corpses to strike. <see cref="RagdollProps.Fading"/> decides the drawing too.
    /// </remarks>
    [TestCase(false, 833)]
    [TestCase(true, 933)]
    public void Show_AGibWithAFadeTime_IsThereToTheTickItsFadeEnds(bool paused, int last)
    {
        CorpseStage stage = new(_ => GibFrames(), Gib() with { FirstTick = 100 })
        {
            FadeTime = 10f, Weightless = true, Clock = paused ? PausedClock.From(200, 300) : ClientClock.None,
        };
        stage.Models.IntervalPerTick = 0.015f;

        stage.Show(last);
        stage.HeldUnits.ShouldBe(1);
        stage.Show(last + 1);
        stage.HeldUnits.ShouldBe(0);
    }

    /// <summary>A thrown prop's index comes round again (`ClientShells.Slots`): the one before it leaves the environment as the next takes its place.</summary>
    [Test]
    public void Join_AnIndexThatComesRoundAgain_TakesTheOneBeforeOut()
    {
        CorpseStage stage = new(_ => GibFrames(), Gib() with { FirstTick = 100 }) { Weightless = true };
        stage.Show(109);
        CorpseBody before = stage.Body;
        stage.Drawn = [Gib() with { FirstTick = 110 }];

        stage.Show(111);

        stage.Body.ShouldNotBeSameAs(before);
        stage.HeldUnits.ShouldBe(1);
    }

    /// <summary>
    /// `m_flLastOriginChangeTime = gpGlobals->curtime` as a ragdoll is made (`ragdoll.cpp:124-125`): the client's clock, which a server pause from 20 to 50
    /// holds 30 ticks behind the demo's.
    /// </summary>
    [Test]
    public void Begin_ACorpseMadeAfterAServerPause_IsStampedWithTheClientsClock()
    {
        ClientClock clock = PausedClock.From(20, 50);
        CorpseStage stage = new(_ => CorpseFixture.Frames(), CorpseFixture.Corpse() with { FirstTick = Death }) { Clock = clock, Weightless = true };

        stage.Show(Death);

        clock.CurTickAt(Death).ShouldBe(Death - 30, 1d, "the control");
        stage.Body.Ragdoll!.LastOriginChange.ShouldBe(clock.CurTickAt(Death) * (double)stage.Models.IntervalPerTick, 1e-6);
    }

    /// <remarks>
    /// **A server pause steps no corpse** (B880 reviews 13d and 14): `PhysicsSimulate` steps by `gpGlobals->frametime`
    /// (`physics.cpp:435-446`), 0 on the frames that run paused. Pause read at 100, unpause at 120.
    /// </remarks>
    [Test]
    public void Show_AGibAcrossAServerPause_HoldsItsPlaceExactlyAndStepsOnAfter()
    {
        ClientClock clock = PausedClock.From(100, 120);
        CorpseStage stage = new(_ => GibFrames(), Gib(thrown: (400f, 0f, 0f)) with { FirstTick = Death }) { Clock = clock };
        stage.Show(100);
        Vector3 before = stage.Models.Corpses.Roots[9];

        stage.Show(120);

        stage.Models.Corpses.Roots[9].ShouldBe(before, "held through the pause, exactly");
        stage.Show(140);
        stage.Models.Corpses.Roots[9].X.ShouldBeGreaterThan(before.X, "the control: it moves on after the pause");
    }

    /// <remarks>
    /// **The shadow reads the simulation, not the death pose** (B702, finding 107): its origin is the root body, with its model's ragdoll radius, and a
    /// falling body is awake every step. The same model on a player is no ragdoll and gets none.
    /// </remarks>
    [Test]
    public void SimulatedShadow_ForASteppedCorpse_IsItsSimulatedRootWithItsModelsRadiusAndNoneForAPlayer()
    {
        CorpseStage stage = Stage(CorpseFixture.Corpse(), CorpseFixture.Frames() with { RagdollRadius = 40f });

        stage.Show(Later);

        Vector3 root = stage.Models.Corpses.Roots[9];
        root.Z.ShouldBeLessThan(-100f, "the control: a second of falling took the root far from the death spot");
        stage.Models.SimulatedShadow(stage.Drawn[0]).ShouldBe(new ProjectedShadows.ShadowPhysics(root, default, 40f, 67));
        stage.Models.SimulatedShadow(stage.Drawn[0] with { ClassName = "CTFPlayer" }).ShouldBeNull();
    }

    /// <remarks>
    /// A gib's shadow is cast from its placement, origin and angles, and it is no ragdoll (B409, finding 107); it is culled where its physics object
    /// is, its box turned with it (`clientleafsystem.cpp:342`, B702).
    /// </remarks>
    [Test]
    public void SimulatedShadow_ForAThrownGib_IsItsPlacementAsItsBoundsAre()
    {
        CorpseStage stage = Stage(Gib(thrown: (400f, 0f, 0f), spin: (0f, 0f, 90f)), GibFrames());

        stage.Show(Later);

        (Vector3 origin, (float Pitch, float Yaw, float Roll) angles) = stage.Models.Corpses.Placements[9];
        origin.X.ShouldBeGreaterThan(300f, "the control: thrown 400 in/s along x for a second");
        angles.ShouldNotBe(default, "the control: the spin turned it");
        stage.Models.SimulatedShadow(stage.Drawn[0]).ShouldBe(new ProjectedShadows.ShadowPhysics(origin, angles, null));

        (Vector3 min, Vector3 max) = stage.Models.RenderBoundsWorldspace(stage.Drawn[0]);
        Vector3.Distance((min + max) * 0.5f, origin).ShouldBeLessThan(2e-3f);
        (max - min).X.ShouldBeGreaterThan(60f, "the control: the model's box, turned by the spin, not a point");
    }

    /// <remarks>
    /// **One physics update a step while the body is on the active list, the last with the exact box, then none** (B702,
    /// finding 107). With no gravity and no blow the corpse is still, so IVP freezes it; vphysics' frozen listener
    /// (`0x1800169c0`) leaves it on the list for that step's walk, where `RagdollIsAsleep` is true and `VPhysicsUpdate` keeps
    /// the exact box (`ragdoll.cpp:194-204`); the next `Simulate` takes it off (`0x180016090`), and no update comes again. The bounds it is culled by are
    /// that box about its root.
    /// </remarks>
    [Test]
    public void Update_ForACorpseIvpFreezes_CountsEveryStepThenCarriesTheExactBoxThenStops()
    {
        CorpseStage stage = new(_ => HulledFrames(), CorpseFixture.Corpse() with { FirstTick = Death }) { Weightless = true };
        int tick = Death - 1;
        CorpseUpdate? update = null;

        while (tick < Death + (66 * 30) && update?.AsleepBounds is null)
        {
            stage.Show(++tick);
            update = stage.Models.Corpses.Updates[9];
            update.Count.ShouldBe(tick - Death + 1, "one update for every step the body was listed");
        }

        (Vector3 min, Vector3 max) = update!.AsleepBounds!.Value;
        (max - min).Length().ShouldBeGreaterThan(1f, "the control: the hull's box, not the origin alone");

        stage.Show(tick + 66);

        stage.Models.Corpses.Updates[9].ShouldBeSameAs(update, "off the active list, so no update for a second");
        ProjectedShadows.ShadowPhysics shadow = stage.Models.SimulatedShadow(stage.Drawn[0])!.Value;
        (shadow.AsleepBounds, shadow.Updates).ShouldBe((update.AsleepBounds, update.Count));
        Vector3 root = stage.Models.Corpses.Roots[9];
        stage.Models.RenderBoundsWorldspace(stage.Drawn[0]).ShouldBe((root + min, root + max));
    }

    /// <remarks>
    /// **Bounds first, then the settle check, in the one update** (`ragdoll.cpp:194-218`). A corpse drifting thirty inches a second
    /// moves less than an inch a step, so `CheckSettleStationaryRagdoll` forces it to sleep five seconds after its death — and
    /// IVP, which sees it move, never froze it. The update that slept it had already set the cube, and the next `Simulate` takes it
    /// off the active list (`vphysics.dll` `0x180016090`), so the cube stands: no asleep box, and no update after.
    /// </remarks>
    [Test]
    public void Update_ForACorpseTheSettleCheckSleeps_KeepsTheCubeAndStops()
    {
        CorpseStage stage = new(_ => HulledFrames(), CorpseFixture.Corpse() with { FirstTick = Death, RagdollVelocity = (30f, 0f, 0f) })
        {
            Weightless = true,
        };

        stage.Show(Death + (66 * 8));

        CorpseUpdate last = stage.Body.Update.ShouldNotBeNull();
        last.AsleepBounds.ShouldBeNull("never found asleep by an update");
        last.Count.ShouldBeInRange(66 * 5, (66 * 5) + 1, "updated every step until the settle check slept it, five seconds after its death");
        stage.Models.Corpses.Roots[9].X.ShouldBeGreaterThan(1f, "the control: it drifted");
    }

    /// <remarks>
    /// **The blow, then the velocity** (`RagdollCreate` then `RagdollApplyAnimationAsVelocity`, `ragdoll.cpp:115`, `:121`), each held to
    /// 2,000 in/s: 40,000 kg·in/s through ten kilos is held to 2,000, and 300 back leaves 1,700. The other way round the velocity is
    /// swallowed and 2,000 is left.
    /// </remarks>
    [Test]
    public void Show_ABlowPastTheLimitAgainstTheVelocity_KeepsTheVelocitysShare()
    {
        CorpseStage stage = new(
            _ => CorpseFixture.Frames(),
            CorpseFixture.Corpse() with { FirstTick = Death, Force = (40000f, 0f, 0f), ForceBone = 0, RagdollVelocity = (-300f, 0f, 0f) })
        {
            Weightless = true,
        };

        stage.Show(Death + 10);
        float before = stage.Models.Corpses.Roots[9].X;
        stage.Show(Death + 11);

        ((stage.Models.Corpses.Roots[9].X - before) * 66f).ShouldBe(1700f, 40f, "a little is lost to the air");
        stage.Body.Blow.ShouldBe((40000f, 0f, 0f));
    }

    /// <remarks>
    /// **The corpse's render and cull bounds are its ragdoll's** — `C_BaseAnimating::GetRenderBounds` answers
    /// `GetRagdollBounds` for a ragdoll and scales it (`c_baseanimating.cpp:4535-4538`, `:4571-4574`), placed at
    /// `GetRenderOrigin`, the ragdoll's origin, with `vec3_angle` (`:4581-4604`) — the box its shadow reads. A falling corpse is
    /// never asleep, so it is the ±40 cube, ×2 for its model scale, about its root.
    /// </remarks>
    [Test]
    public void RenderBounds_ForASteppedCorpse_AreItsRagdollCubeScaledAboutItsRoot()
    {
        CorpseStage stage = Stage(
            CorpseFixture.Corpse() with { Pose = new ScenePose { Scale = 2f, Yaw = 30f } }, CorpseFixture.Frames() with { RagdollRadius = 40f });

        stage.Show(Later);

        Vector3 root = stage.Models.Corpses.Roots[9];
        root.Z.ShouldBeLessThan(-100f, "the control: it fell from the death spot");
        stage.Models.RenderBounds(stage.Drawn[0]).ShouldBe((new Vector3(-80f), new Vector3(80f)));
        stage.Models.RenderBoundsWorldspace(stage.Drawn[0]).ShouldBe((root - new Vector3(80f), root + new Vector3(80f)));
    }

    /// <remarks>
    /// **A gib's mass centre is its placement plus its body's mass centre turned by it** (B746): <c>GetMassCenterLocalSpace()</c>
    /// through <c>CollisionToWorldSpace</c>, what <c>GetObserverCamOrigin</c> stands on (<c>c_tf_player.cpp:6826-6829</c>). The turn here is the
    /// angles' own matrix (<c>AngleMatrix</c>), a route apart from the quaternion the code turns by.
    /// </remarks>
    [TestCase(0f)]
    [TestCase(90f)]
    public void MassCentres_ForAFallingGib_IsItsPlacementPlusItsBodysMassCentreTurned(float spin)
    {
        PropModels.ModelFrames frames = GibFrames(new Vector3(0.1f, 0f, 0f));
        CorpseStage stage = Stage(Gib(spin: (0f, 0f, spin)), frames);

        stage.Show(Later);

        Vector3 offset = frames.Ragdoll!.Elements[0].MassCenter;
        offset.Length().ShouldBeGreaterThan(1f, "the control: the hull's mass centre is off its origin");
        (Vector3 origin, (float Pitch, float Yaw, float Roll) angles) = stage.Models.Corpses.Placements[9];
        (MathF.Abs(angles.Yaw) > 10f).ShouldBe(spin > 0f, "the control: the spin turned it");
        Vector3.Distance(stage.Models.Corpses.MassCentres[9], origin + AngleMatrix(angles, offset)).ShouldBeLessThan(2e-3f);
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

    /// <remarks>
    /// **A decapitated head rolls less** (B746): <c>CreatePlayerGibs</c> multiplies its rotational damping by six "so it
    /// doesn't roll so much" (<c>c_tf_player.cpp:7492-7499</c>). So a head whose <c>.phy</c> says 0.5 turns exactly as a
    /// piece whose <c>.phy</c> says 3, and the piece at 0.5 is the control that the damping matters. Slow enough that neither yaw wraps.
    /// </remarks>
    [Test]
    public void Placements_ForASpunHead_TurnAsAPieceWithSixTimesItsDamping()
    {
        static float Turned(string className, float rotationDamping)
        {
            CorpseStage stage = Stage(Gib(spin: (0f, 0f, 60f)) with { ClassName = className }, GibFrames(rotationDamping: rotationDamping));
            stage.Show(Later);
            return stage.Models.Corpses.Placements[9].Angles.Yaw;
        }

        float head = Turned(RagdollProps.HeadGibClassName, 0.5f);

        MathF.Abs(Turned(RagdollProps.GibClassName, 0.5f) - head).ShouldBeGreaterThan(10f, "the control: the damping matters");
        head.ShouldBe(Turned(RagdollProps.GibClassName, 3f));
    }

    /// <remarks>
    /// **A decapitated body is seeded with its head on** (B746): the engine seeds from the player's own bones
    /// (<c>GetRagdollInitBoneArrays</c>), which no decapitation touched, and <c>BuildDecapitatedTransformations</c> runs only
    /// under <c>!m_bBaseTransform</c> (<c>c_tf_player.cpp:8836</c>). It falls exactly as the same body with the head kept, and is drawn with its head
    /// scaled to nothing, after the physics drove the bones (<c>:8829-8840</c>).
    /// </remarks>
    [Test]
    public void Show_ADecapitatedBody_FallsAsWithItsHeadOnAndIsDrawnWithout()
    {
        static (Vector3 Root, float Head) Fallen(bool decapitated)
        {
            CorpseStage stage = Stage(
                CorpseFixture.Corpse() with { Pose = new ScenePose { Yaw = 40f, Decapitated = decapitated }, RagdollVelocity = (0f, 30f, 0f) },
                HeadFrames());
            stage.Show(Later);
            float[] head = stage.Models.SkinningOf(9).ShouldNotBeNull().Item2[0];
            return (stage.Models.Corpses.Roots[9], new Vector3(head[0], head[4], head[8]).Length());
        }

        (Vector3 kept, float whole) = Fallen(decapitated: false);
        kept.Z.ShouldBeLessThan(-100f, "the control: a second of falling");
        whole.ShouldBe(1f, 1e-4f);

        (Vector3 root, float gone) = Fallen(decapitated: true);
        root.ShouldBe(kept);
        gone.ShouldBe(0f, 1e-4f);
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
        CorpseStage stage = Stage(
            CorpseFixture.Corpse() with { Pose = new ScenePose { HeadSmashClass = headSmashClass } }, HeadFrames("bip_neck", "prp_cig"));

        stage.Show(Later);

        float[] cigarette = stage.Models.SkinningOf(9).ShouldNotBeNull().Item2[2];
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
        static Vector3 Asked(bool decapitated, string name)
        {
            CorpseStage stage = Stage(
                CorpseFixture.Corpse() with { Pose = new ScenePose { Decapitated = decapitated } },
                HeadFrames() with
                {
                    Attachments =
                    [
                        new StudioAttachment("head", 0u, 0, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 10f]),
                        new StudioAttachment("eyes", 0u, 0, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 10f]),
                    ],
                });
            stage.Show(Later);
            (float x, float y, float z) = stage.Models.AttachmentPosition(9, name).ShouldNotBeNull();
            return new Vector3(x, y, z);
        }

        Vector3 whole = Asked(decapitated: false, "head");

        Vector3.Distance(Asked(decapitated: true, "head"), whole).ShouldBeLessThan(1e-3f);
        Vector3.Distance(Asked(decapitated: true, "eyes"), whole).ShouldBe(10f, 1e-3f, "the control: the zeroed bone's own origin");
    }

    /// <summary>A body whose one solid is on its head, with a hull, so its orientation turns how it lands.</summary>
    /// <param name="more">Further bones, children of the head.</param>
    private static PropModels.ModelFrames HeadFrames(params string[] more)
    {
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones(["bip_head", .. more]);
        return CorpseFixture.Frames() with
        {
            Skinned = model,
            Ragdoll = RagdollBody.Build(OneSolid("bip_head", 10f, 0f, new Vector3(0.05f, 0f, 0f)), model.Bones)!,
        };
    }

    /// <summary>A gib's frames as a real gib model loads: BAKED, no skeleton, one prop body from its <c>.phy</c>.</summary>
    /// <remarks>Measured on `cp_process_f12`: every `soldiergib00N.mdl` loads with a prop body and <c>Skinned</c> null.</remarks>
    private static PropModels.ModelFrames GibFrames(Vector3 massCenter = default, float rotationDamping = 0f) =>
        CorpseFixture.Frames() with { Skinned = null, Ragdoll = RagdollBody.BuildProp(OneSolid("gib_reference", 5f, rotationDamping, massCenter))! };
}
