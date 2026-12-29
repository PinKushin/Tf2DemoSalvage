using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Packing entity models once and posing them with a matrix.
/// </summary>
/// <remarks>
/// **The arrangement is the engine's**: model-space vertices in a buffer that never changes, and a
/// matrix per instance handed to the shader. The first version of this transformed every vertex on
/// the processor each frame, which is exactly the work <c>LoadBoneMatrix</c> exists to avoid.
///
/// Tested with a fake loader, because reading a model needs the map's pakfile and the game's
/// archives while the parts worth checking are the packing and the matrix.
/// </remarks>
public sealed class EntityModelsTests
{
    [Test]
    public void EntityModels_AModel_IsPackedInItsOwnCoordinates()
    {
        // **Not moved to where the entity stands**, which is the whole difference from the version
        // this replaced. The vertex keeps the model's own coordinates and the matrix carries the
        // placement, so the buffer can be uploaded once and never touched again.
        EntityModelSet models = new();

        models.Add([Prop("models/props/crate.mdl", x: 100f, y: 200f, z: 30f)], OneTriangle);

        models.Vertices.Count.ShouldBe(3);
        models.Vertices[0].X.ShouldBe(1f, 1e-4f);
        models.Vertices[0].Y.ShouldBe(0f, 1e-4f);
        models.Vertices[0].Depth.ShouldBe(0f, 1e-4f);
    }

    [Test]
    public void Add_ThreePropsOfOneModel_PacksTheModelOnce()
    {
        // A match carries many copies of one rocket. Packing per instance would multiply the
        // buffer by the number of entities and defeat the arrangement entirely.
        EntityModelSet models = new();

        models.Add(
            [
                Prop("models/props/crate.mdl", x: 10f),
                Prop("models/props/crate.mdl", x: 20f),
                Prop("models/props/crate.mdl", x: 30f),
            ],
            OneTriangle);

        models.Count.ShouldBe(1);
        models.Vertices.Count.ShouldBe(3);
    }

    [Test]
    public void EntityModels_EachInstance_CarriesItsOwnPlacement()
    {
        // Three entities, one model, three matrices. The translation lives in the last row.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            Prop("models/props/crate.mdl", x: 10f),
            Prop("models/props/crate.mdl", x: 20f),
        ];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.Count.ShouldBe(2);
        instances[0].Matrix[12].ShouldBe(10f, 1e-4f);
        instances[1].Matrix[12].ShouldBe(20f, 1e-4f);
    }

    [Test]
    public void Instances_APassWithDebugOff_KeysNoReportSoTheNextEnabledPassPrints()
    {
        // **The wiring of B586**: `Instances` must read the level for its pass. Without that read the
        // disabled pass keys the model and the enabled one says nothing.
        RecordingLoggerFactory loggers = new();
        loggers.Recorder.DebugOff = true;
        EntityModelSet models = new(loggers);
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", entity: 7)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);
        loggers.Recorder.DebugOff = false;
        models.Instances(props, instances);

        loggers.Recorder.Count("animating").ShouldBe(1);
    }

    [Test]
    public void Instances_AModelThatDidNotLoad_IsNotDrawn()
    {
        // Otherwise the renderer sets a matrix and draws nothing, once per frame per missing
        // model - invisible in the picture and pure cost.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/props/missing.mdl")];

        models.Add(props, _ => null);
        models.Instances(props, instances);

        instances.ShouldBeEmpty();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Instances_AModelThatDeclaresNoMeshes_DrawsNothingAndIsNotTalliedAsNoGeometry(bool skinned)
    {
        // **B158**: comp_stage_cam.mdl is a rig with no meshes. It draws nothing by design, so counting it in
        // `EverNoGeometry` — "a load failure" — would move the ERROR off the screen and into the census.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props_ui/comp_stage_cam.mdl")];

        models.Add(props, path => Meshless(path, skinned, declares: true));
        models.Instances(props, instances);

        instances.ShouldBeEmpty();
        models.Tally.EverNoGeometry.ShouldBeEmpty();
    }

    [Test]
    public void Instances_AModelWithEmptyGeometryThatDeclaresMeshes_IsTalliedAsNoGeometry()
    {
        // The control: empty geometry WITHOUT the declaration is still the failure the tally exists to name.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/hollow.mdl")];

        models.Add(props, path => Meshless(path, skinned: false, declares: false));
        models.Instances(props, instances);

        models.Tally.EverNoGeometry.ShouldContainKey("models/props/hollow.mdl");
    }

    [TestCase(false, "extents ")]
    [TestCase(true, "extents ")]
    [TestCase(true, "posed ")]
    public void Instances_AModelThatDeclaresNoMeshes_LogsNoExtentFoldedOverNothing(bool skinned, string line)
    {
        // An extent over zero corners is MaxValue..MinValue, a box that names nothing (B158 review item 9).
        RecordingLoggerFactory loggers = new();
        EntityModelSet models = new(loggers);
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props_ui/comp_stage_cam.mdl")];

        models.Add(props, path => Meshless(path, skinned, declares: true));
        models.Instances(props, instances);

        loggers.Recorder.Count(line + "models/props_ui/comp_stage_cam.mdl").ShouldBe(0);
    }

    [TestCase(false, "extents ")]
    [TestCase(true, "extents ")]
    [TestCase(true, "posed ")]
    public void Instances_AModelWithATriangle_LogsItsExtent(bool skinned, string line)
    {
        // The control: the instrument above does see these lines for a model with corners.
        RecordingLoggerFactory loggers = new();
        EntityModelSet models = new(loggers);
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl")];

        models.Add(props, path => skinned ? ModelFramesFixture.OneSecondLoop(path) : OneTriangle(path));
        models.Instances(props, instances);

        loggers.Recorder.Count(line + "models/props/crate.mdl").ShouldBeGreaterThan(0);
    }

    private static PropModels.ModelFrames Meshless(string path, bool skinned, bool declares) =>
        (skinned ? ModelFramesFixture.OneSecondLoop(path) : OneTriangle(path)) with
        {
            Geometry = [System.Array.Empty<PropVertex>()],
            DeclaresNoMeshes = declares,
        };

    [Test]
    public void Add_WithNoGeometrySourceSet_PacksNothingRatherThanThrowing()
    {
        // **Every frame before a map is read takes this path**, and there are a lot of them: the
        // viewer pumps frames from the moment the window opens. Answering nothing is what lets the
        // source be set once at map load rather than null-checked at each call — the null-object
        // shape D83 settled on.
        EntityModelSet models = new();

        Should.NotThrow(() => models.Add([Prop("models/props/crate.mdl")]));

        models.Vertices.ShouldBeEmpty();
    }

    [Test]
    public void Add_WithAGeometrySourceSet_PacksThroughIt()
    {
        // **The control for the case above**, and the one that makes it a measurement rather than
        // an assertion that packing never works. Same prop, same call, only the source differs.
        EntityModelSet models = new()
        {
            Geometry = OneTriangle,
        };

        models.Add([Prop("models/props/crate.mdl")]);

        models.Vertices.Count.ShouldBe(3);
    }

    [Test]
    public void EntityModels_AFailedModel_IsNotRetriedEveryFrame()
    {
        // Asking again sixty times a second buries the log in one repeated line, which is how a
        // real missing asset stops being noticeable.
        EntityModelSet models = new();
        int attempts = 0;

        SceneProp[] props = [Prop("models/props/missing.mdl")];

        for (int frame = 0; frame < 5; frame++)
        {
            models.Add(
                props,
                _ =>
                {
                    attempts++;
                    return null;
                });
        }

        attempts.ShouldBe(1);
    }

    [Test]
    public void Add_ASpriteABrushAndAModel_HandsAllButTheSpriteToTheLoader()
    {
        // **This test asserted that `*3` was withheld too, and that was right until it wasn't.**
        // The original reasoning — "neither is a .mdl, and giving either to a studio loader draws
        // nothing while reporting nothing" — was sound when the loader could only read .mdl files.
        // A `*3` now resolves to geometry the map itself built from its models lump (B71), so
        // withholding it is what draws nothing: it is the door.
        //
        // The sprite half is unchanged and still load-bearing. A .spr is a camera-facing quad with
        // no geometry of its own, and nothing has been built to make one.
        //
        // Kept as one test rather than split, because the point is the boundary between the two
        // and a boundary is only visible with both sides in it.
        EntityModelSet models = new();
        List<string> asked = [];

        models.Add(
            [Prop("*3"), Prop("sprites/glow06.spr"), Prop("models/props/crate.mdl")],
            path =>
            {
                asked.Add(path);
                return OneTriangle(path);
            });

        asked.ShouldBe(["*3", "models/props/crate.mdl"]);
    }

    [Test]
    public void EntityModels_EveryBatch_CoversTheVerticesItClaims()
    {
        // Batches index into one shared buffer, so a wrong offset draws another model's triangles
        // with this model's texture - which looks like a texture bug and is an arithmetic one.
        EntityModelSet models = new();

        SceneProp[] props = [Prop("models/props/crate.mdl"), Prop("models/props/barrel.mdl")];

        models.Add(
            props,
            path => path.Contains("barrel", StringComparison.Ordinal)
                ? new PropModels.ModelFrames(
                    [new PropVertex[] { new(0f, 0f, 0f, 0f, 0f, MaterialIndex: 7) }],
                    new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)>
                    {
                        [0] = (0, 1, 0f),
                    },
                    [0],
                    [true])
                : OneTriangle(path));

        List<WorldBatch> all =
            [.. props.SelectMany(prop => models.Batches(prop.ModelPath))];

        all.Sum(batch => batch.VertexCount).ShouldBe(models.Vertices.Count);

        foreach (WorldBatch batch in all)
        {
            (batch.FirstVertex + batch.VertexCount)
                .ShouldBeLessThanOrEqualTo(models.Vertices.Count);
        }
    }

    /// <summary>A triangle whose first corner sits one unit along the model's own X.</summary>
    /// <remarks>
    /// One baked frame, which is what a model that does not animate has. The frame machinery is
    /// exercised against real models in the content tests; here it should stay out of the way.
    /// </remarks>
    /// <summary>That an instance carries the two-pass flag its MODEL declared.</summary>
    /// <remarks>
    /// **The join, which neither side's tests can see.** `StudioModel` reads the flag out of a real
    /// `.mdl` and passes whether or not anything carries it forward; `RenderGroups` decides from a
    /// boolean and passes whether or not that boolean ever came from a file. Between them is this
    /// assignment, and an assignment that was never written is exactly the shape of no-op this
    /// project has shipped three times with a green suite — see
    /// `docs/memory/output-level-assertion-or-it-is-not-done.md`.
    ///
    /// **The control is the second prop**, packed by the same call from a model that declares
    /// nothing. Without it, an implementation that hardcoded `TwoPass: true` would pass — and a
    /// hardcoded `false` is the more likely mistake, since it is the parameter's default.
    /// </remarks>
    [Test]
    public void Instances_AModelDeclaringMostlyOpaque_CarryTheTwoPassFlag()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            Prop("models/props/glass.mdl", x: 10f, entity: 1),
            Prop("models/props/crate.mdl", x: 20f, entity: 2),
        ];

        models.Add(
            props,
            path => path.Contains("glass", StringComparison.Ordinal)
                ? OneTriangle(path) with { TwoPass = true }
                : OneTriangle(path));

        models.Instances(props, instances);

        instances.Count.ShouldBe(2);

        instances[0].TwoPass.ShouldBeTrue("the glass model declared $mostlyopaque");
        instances[1].TwoPass.ShouldBeFalse("the crate declared nothing");
    }

    /// <summary>
    /// `IsFollowingEntity` reaches the draw, which halves no model that follows another (`c_baseanimating.cpp:3232-3252`, B1206). A merged one with a
    /// parent need not follow it, as a map's `MOVETYPE_PUSH` prop does not.
    /// </summary>
    [Test]
    public void Instances_AModelThatFollowsAnother_SaysSo()
    {
        SceneProp[] props =
        [
            Prop("models/props/crate.mdl", x: 20f, entity: 1),
            Prop("models/props/glass.mdl", entity: 2, attachedTo: 1) with { BoneMerged = true, Follows = true },
            Prop("models/props/lamp.mdl", entity: 3, attachedTo: 1) with { BoneMerged = true },
        ];

        Instanced(props, attachments: []).Select(static instance => (instance.EntityIndex, instance.Follows))
            .ShouldBe([(1, false), (2, true), (3, false)], ignoreOrder: true);
    }

    /// <summary>
    /// A model attached to an item is drawn inside the item's draw with the item's flags (`econ_entity.cpp:103-147`, B1206): it follows as the item does,
    /// is two-pass as the item is, and is listed as the item, whatever its own model says.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void Instances_AModelAttachedToAnItem_IsListedAsTheItem(bool follows, bool itemIsTwoPass)
    {
        const string Item = "models/props/glass.mdl", Light = "models/props/light.mdl";

        ModelInstance light = Instanced(
                [Prop(Item, entity: 2) with { Follows = follows }],
                [Light],
                path => OneTriangle(path) with { TwoPass = path == Item ? itemIsTwoPass : !itemIsTwoPass })
            .Single(static instance => instance.ModelPath == Light);

        (light.Follows, light.TwoPass, light.DrawnInside?.ModelPath).ShouldBe((follows, itemIsTwoPass, Item));
    }

    private static List<ModelInstance> Instanced(SceneProp[] props, string[] attachments, Func<string, PropModels.ModelFrames>? load = null)
    {
        EntityModelSet models = new() { Attachments = _ => attachments };
        List<ModelInstance> instances = [];
        Func<string, PropModels.ModelFrames> from = load ?? OneTriangle;

        models.Add([.. props, .. attachments.Select(static (path, at) => Prop(path, entity: 90 + at))], path => from(path));
        models.Instances(props, instances);
        return instances;
    }

    private static PropModels.ModelFrames OneTriangle(string path) =>
        ModelFramesFixture.OneTriangle(path);

    [Test]
    public void Instances_AWornItem_IsDrawnWhereItsWearerIs()
    {
        // **A bone-merged entity has no position of its own and is not sent one.** FollowEntity
        // zeroes local origin and angles, because the client takes the parent's bone matrices
        // outright (shared/baseentity_shared.cpp:2360). So a hat recorded at (0,0,0) must end up
        // wherever the player is, and drawing it at its own pose puts every cosmetic in the match
        // in one heap at the map origin.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            Prop("models/player/scout.mdl", x: 500f, entity: 7),
            Prop("models/player/items/hat.mdl", entity: 40, attachedTo: 7),
        ];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.Count.ShouldBe(2);

        // The hat's own pose is the origin; its wearer stands at 500.
        instances[1].Matrix[12].ShouldBe(500f, 1e-4f);
    }

    [Test]
    public void Instances_AWornItemWhoseWearerIsNotDrawn_IsNotDrawnEither()
    {
        // **The control, and it is the one that decides where the failure shows.** Without it a
        // hat whose wearer is dead, out of the visible set or failed to load keeps the only pose
        // it has — the world origin — and hangs in mid-air near the middle of the map. That reads
        // as a stray prop rather than as a missing player.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/player/items/hat.mdl", entity: 40, attachedTo: 7)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.ShouldBeEmpty();
    }

    [Test]
    public void Instances_ASkinnedModel_IsPosedAndPlacedWithoutThrowing()
    {
        // **This is the test that was missing, and its absence shipped a crash on the first frame
        // of playback.** Every other case in this file loads OneTriangle, which is BAKED — so
        // nothing here had ever driven Instances() with a model carrying a skeleton, and the whole
        // skinned path was reachable only by launching the viewer.
        //
        // What it caught, once written: PlacementOf handed a sixteen-float model matrix to
        // something expecting Valve's twelve-float matrix3x4_t, and Array.CopyTo threw
        // `Destination array was not long enough` the instant a demo played. The length mismatch
        // was the lucky half — two forms of the same size would have transposed silently and drawn
        // a plausible wrong pose.
        //
        // Note it does not need bones to be useful: the placement is computed before any bone
        // count is consulted, so even a skeleton of one bone exercises the crossing.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/player/scout.mdl", x: 300f, y: -40f, z: 12f, entity: 5)];

        models.Add(props, OneSkinnedBone);
        models.Instances(props, instances, seconds: 0.25d);

        instances.Count.ShouldBe(1);

        // Bones came back, so the pose path ran rather than being skipped.
        instances[0].Bones.ShouldNotBeNull();
        instances[0].Bones!.Count.ShouldBe(1);

        // **The model matrix is identity, and that is the D88 contract.** A skinned model's bones
        // are in WORLD space, so placing it again would move it twice. The control is the baked
        // case above, whose matrix carries its position — if this ever starts carrying 300 too,
        // the two conventions have been crossed back.
        instances[0].Matrix[12].ShouldBe(0f, 1e-4f);
        instances[0].Matrix[13].ShouldBe(0f, 1e-4f);
        instances[0].Matrix[14].ShouldBe(0f, 1e-4f);

        // And the placement reached the BONES instead — which is the other half of the same claim,
        // and what makes the identity above correct rather than merely empty.
        instances[0].Bones![0][3].ShouldBe(300f, 1e-3f);
        instances[0].Bones![0][7].ShouldBe(-40f, 1e-3f);
        instances[0].Bones![0][11].ShouldBe(12f, 1e-3f);
    }

    /// <remarks>
    /// **The pose writes its own half and leaves the other standing** (B581 rung 3, <see cref="PoseHalvesConformanceTests"/>):
    /// the frame in flight draws from the other half's skinning matrices while this one is posed.
    /// </remarks>
    [Test]
    public void Instances_InTheOtherPoseHalf_LeavesTheFirstHalfsSkinningUntouched()
    {
        EntityModelSet models = new();
        List<ModelInstance> drawn = [];
        List<ModelInstance> posing = [];

        models.Add([Prop("models/player/scout.mdl", x: 300f, entity: 5)], OneSkinnedBone);
        models.PoseHalf = 0;
        models.Instances([Prop("models/player/scout.mdl", x: 300f, entity: 5)], drawn, seconds: 0.25d);
        float[] inFlight = drawn[0].Bones.ShouldNotBeNull()[0];

        models.PoseHalf = 1;
        models.Instances([Prop("models/player/scout.mdl", x: 900f, entity: 5)], posing, seconds: 0.5d);

        inFlight[3].ShouldBe(300f, 1e-3f, "the half in flight was rewritten by the next pose");
        posing[0].Bones.ShouldNotBeNull()[0][3].ShouldBe(900f, 1e-3f);
    }

    /// <remarks>
    /// **A decal's query never writes what a draw was handed** (review of rung 3): `SkinningOf` runs between frames, when
    /// the pose half last written is the one in flight, so it builds into buffers of its own. The values agree; the arrays
    /// are not the drawn ones.
    /// </remarks>
    [Test]
    public void SkinningOf_AfterThePose_BuildsIntoItsOwnBuffersNotTheDrawnOnes()
    {
        EntityModelSet models = new();
        List<ModelInstance> drawn = [];

        models.Add([Prop("models/player/scout.mdl", x: 300f, entity: 5)], OneSkinnedBone);
        models.Instances([Prop("models/player/scout.mdl", x: 300f, entity: 5)], drawn, seconds: 0.25d);
        IReadOnlyList<float[]> handed = drawn[0].Bones.ShouldNotBeNull();

        IReadOnlyList<float[]> queried = models.SkinningOf(5).ShouldNotBeNull().Bones;

        queried[0].ShouldNotBeSameAs(handed[0], "the query rewrote the drawn skinning matrix");
        queried[0].ShouldBe(handed[0], "the control: the same bones, the same matrices");
    }

    /// <remarks>
    /// **A level's query buffers go with the level**, as both pose halves' do (`LevelShutdown`): entity 5 on the next map is
    /// another entity, and a buffer kept from the last one would be reused under it.
    /// </remarks>
    [Test]
    public void SkinningOf_AfterALevelShutdown_BuildsIntoANewBuffer()
    {
        EntityModelSet models = new();
        List<ModelInstance> drawn = [];

        models.Add([Prop("models/player/scout.mdl", x: 300f, entity: 5)], OneSkinnedBone);
        models.Instances([Prop("models/player/scout.mdl", x: 300f, entity: 5)], drawn, seconds: 0.25d);
        float[] before = models.SkinningOf(5).ShouldNotBeNull().Bones[0];

        models.LevelShutdown();
        models.Add([Prop("models/player/scout.mdl", x: 300f, entity: 5)], OneSkinnedBone);
        models.Instances([Prop("models/player/scout.mdl", x: 300f, entity: 5)], drawn, seconds: 0.25d);
        float[] after = models.SkinningOf(5).ShouldNotBeNull().Bones[0];

        after.ShouldNotBeSameAs(before, "the query's buffer outlived the level");
    }

    /// <remarks>The control: within one half, the skinning is rewritten in place, as before the halves (no allocation).</remarks>
    [Test]
    public void Instances_InTheSamePoseHalfNextFrame_RewritesItsSkinningInPlace()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        models.Add([Prop("models/player/scout.mdl", x: 300f, entity: 5)], OneSkinnedBone);
        models.Instances([Prop("models/player/scout.mdl", x: 300f, entity: 5)], instances, seconds: 0.25d);
        float[] first = instances[0].Bones.ShouldNotBeNull()[0];

        models.Instances([Prop("models/player/scout.mdl", x: 900f, entity: 5)], instances, seconds: 0.5d);

        instances[0].Bones.ShouldNotBeNull()[0].ShouldBeSameAs(first);
        first[3].ShouldBe(900f, 1e-3f);
    }

    [Test]
    public void Instances_AWeaponMergedOntoAPlayer_IsWhereThePlayerIsRatherThanAtTheOrigin()
    {
        // **This is the seam that broke, and nothing covered it.** WeaponMergeContentTests drives
        // AnimatingEntity directly with real TF2 models and passes either way; the defect was in
        // how EntityModelSet FEEDS it. So this is the same claim one layer up, where the wiring is.
        //
        // What went wrong: a followed entity's placement was taken from its own networked pose,
        // which FollowEntity zeroes — so the weapon built at the map origin. Valve resolves it
        // instead: CalcAbsolutePosition branches on EF_BONEMERGE into MoveToAimEnt, which sets the
        // absolute origin to the PARENT's (c_baseentity.cpp:4387, :4294). Eight of nine weapons in
        // a real demo were drawn in the middle of the map.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            Prop("models/player/demo.mdl", x: 800f, y: 250f, entity: 2),

            // Its own pose is the origin, exactly as the wire sends a bone-merged entity.
            Prop("models/weapons/c_models/c_stickybomb.mdl", entity: 359, attachedTo: 2),
        ];

        // **The weapon has a bone the player does NOT, and that is what makes this test able to
        // fail.** Its first attempt gave both models a single bone called `root`, so the merge
        // supplied the position and the test passed with the defect reverted — insensitive to the
        // manipulation it was written for. A real weapon shares two bones of five with its wielder;
        // the unshared ones are the only place the entity's own placement shows.
        models.Add(
            props,
            path => path.Contains("player", StringComparison.Ordinal)
                ? Skinned("weapon_bone")
                : Skinned("weapon_bone", "muzzle"));

        models.Instances(props, instances);

        instances.Count.ShouldBe(2);
        instances[1].Bones.ShouldNotBeNull();

        // The MATCHED bone, which the merge places. This passes either way and is here as the
        // control that the merge itself works.
        instances[1].Bones![0][3].ShouldBe(800f, 1e-3f);

        // The unmatched CHILD bone, which rides its merged parent — Valve's GetBone( parent ) at
        // c_baseanimating.cpp:1595. Also passes either way; kept because it is the behaviour B180
        // was about and it should stay true.
        instances[1].Bones![1][3].ShouldBe(800f, 1e-3f);
    }

    [Test]
    public void Instances_AWornItemSharingNoBoneName_IsStillPlacedOnItsWearer()
    {
        // **The case that exposes the entity's own placement, and the two above do not.** A bone
        // that merges takes the wearer's matrix; an unmatched bone with a matched PARENT rides that
        // parent. Only an unmatched ROOT is built from the entity's own placement — so only an item
        // sharing NO name with its wearer can tell a resolved placement from an unresolved one.
        //
        // It is not a contrived shape, and it is deliberately not named after one item. A halo, an
        // MvM canteen and a spy's sapper all merge nothing with what they hang from (B82) —
        // `mvm_flask_generic` is in the very demo that showed the defect. The spellbook is the
        // usual example in this repository and is a poor one: its single bone called `mvm` makes it
        // unusual rather than representative, and a test that rested on it would invite the reply
        // that the item is abnormal.
        //
        // What the case actually is: any item whose ROOT bone finds no counterpart.
        //
        // Valve resolves it in CalcAbsolutePosition, which branches on EF_BONEMERGE into
        // MoveToAimEnt and sets the absolute origin to the PARENT's (c_baseentity.cpp:4387, :4294).
        // Reading the networked LOCAL pose instead gives (0,0,0), because FollowEntity zeroes it —
        // and the item is drawn in the middle of the map.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            Prop("models/player/demo.mdl", x: 800f, y: 250f, entity: 2),
            Prop("models/player/items/worn.mdl", entity: 41, attachedTo: 2),
        ];

        models.Add(
            props,
            path => path.Contains("player/items", StringComparison.Ordinal)
                ? Skinned("its_own_root")
                : Skinned("bip_head"));

        models.Instances(props, instances);

        instances.Count.ShouldBe(2);
        instances[1].Bones.ShouldNotBeNull();

        instances[1].Bones![0][3].ShouldBe(
            800f,
            1e-3f,
            "an item that merges nothing is placed by its own entity transform, which for a " +
            "followed entity is its parent's — otherwise it draws at the map origin");
    }

    /// <summary>A skinned model carrying the named bones and one triangle.</summary>
    private static PropModels.ModelFrames Skinned(params string[] bones) =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones(bones));

    /// <summary>A model with one bone and one triangle weighted to it.</summary>
    /// <remarks>
    /// The smallest thing that is genuinely SKINNED rather than baked — which is the only property
    /// the test above needs, and the property nothing else in this file has.
    /// </remarks>
    private static PropModels.ModelFrames? OneSkinnedBone(string path) =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithOneBone());

    [Test]
    public void Instances_APropAtKRenderNone_IsNotDrawn()
    {
        // **`C_BaseEntity::ShouldDraw`'s first test** (`c_baseentity.cpp:1447`): *"Some rendermodes
        // prevent rendering"*. Eighteen `func_door`s on `cp_fulgur` declare `rendermode 10`, their
        // brushwork is painted `METAL/CHICKEN_WIRE001`, and drawing it stood a coarse wire panel in
        // every setup gate's doorway in front of the grate props (B240).
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/props/crate.mdl") with { Pose = Hidden() }];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.ShouldBeEmpty();
    }

    /// <summary>
    /// A rocket's `DrawModel` returns 0 for its first 0.2 s (`tf_weaponbase_rocket.cpp:237-244`), and a shadow is drawn by the
    /// same call (`clientshadowmgr.cpp:3774`), so it has neither. In the scene all the same (B1024).
    /// </summary>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Instances_AProjectileThatDrawsNoModelYet_HasNeitherModelNorShadow(bool young, int drawn)
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        List<ModelInstance> shadows = [];
        SceneProp[] props = [Prop("models/weapons/w_models/w_rocket.mdl") with { DrawsNoModel = young }];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);
        models.ShadowInstances(props, shadows);

        (instances.Count, shadows.Count).ShouldBe((drawn, drawn));
    }

    [Test]
    public void Instances_APropAtAnyOtherRenderMode_IsDrawn()
    {
        // **The control, and it is the one that keeps this from deleting the game.** Only
        // `kRenderNone` refuses; every other mode is a BLEND and still draws, differently. A rule
        // written as "the mode is not normal" would remove 410 of a real match's 1,973 entities
        // rather than the 118 that ask for it.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            Prop("models/props/crate.mdl") with
            {
                Pose = new ScenePose { Scale = 1f, RenderMode = 4 },
            },
        ];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.ShouldHaveSingleItem();
    }

    [Test]
    public void Instances_AChildOfAKRenderNoneParent_StillFindsItsParent()
    {
        // **The case the first attempt at this broke, and it broke it completely** (B240). Putting
        // the render-mode test in `EntityState.IsDrawn` removed the invisible doors from the SCENE,
        // and every grate prop is parented to one — so the children lost the transform they hang
        // off and every gate vanished. The owner: *"now no gate is drawing at all"*.
        //
        // `CalcAbsolutePosition` (`c_baseentity.cpp:4350`) composes a child onto its parent's
        // transform without ever asking whether the parent renders. So the parent must stay in the
        // list, and only its DRAWING is refused.
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            Prop("models/props/door.mdl", x: 100f, entity: 5) with { Pose = Hidden(100f) },
            Prop("models/props/grate.mdl", entity: 6, attachedTo: 5),
        ];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.ShouldHaveSingleItem("the door is refused and the grate is not");
    }

    /// <summary>A pose at <c>kRenderNone</c> — the mode eighteen of cp_fulgur's doors declare.</summary>
    private static ScenePose Hidden(float x = 0f) =>
        new() { X = x, Scale = 1f, RenderMode = 10 };

    /// <summary>One triangle with a real render box, so the cull has something to test.</summary>
    /// <remarks>
    /// **<see cref="OneTriangle"/> declares no bounds and therefore cannot be culled**, which is
    /// correct — `WorldSpaceBounds.IsPlaced` keeps a model whose box is degenerate rather than
    /// point-testing it at the map origin. The first version of the cull test used it and failed for
    /// that reason, which is the empty-box rule working rather than the cull being broken
    /// (`docs/memory/an-empty-box-must-never-cull.md`).
    /// </remarks>
    private static PropModels.ModelFrames BoxedTriangle(string path) => ModelFramesFixture.BoxedTriangle(path);

    /// <summary>A frustum looking down +X from the origin, as the engine builds one.</summary>
    private static ViewFrustum LookingAlongX() =>
        ViewFrustum.Perspective(
            origin: (0f, 0f, 0f),
            forward: (1f, 0f, 0f),
            right: (0f, -1f, 0f),
            up: (0f, 0f, 1f),
            nearZ: 1f,
            farZ: 10000f,
            fovX: 90f,
            fovY: 60f);

    /// <remarks>
    /// **`CollateRenderablesInLeaf` culls BEFORE anything is posed** — `CalcRenderableWorldSpaceAABB`
    /// then `engine->CullBox`, and only what survives is ever handed to `DrawModel` and so to
    /// `SetupBones` (`clientleafsystem.cpp:1574`). This project culled at draw time instead, so bone
    /// setup, lighting and skinning ran for every prop in the tick and the survivors were chosen
    /// afterwards — 600 posed per rebuild on `tf2-2026-pub-pov-clean` (B254).
    ///
    /// The prop here is a long way behind the camera, so a correct implementation never reaches its
    /// pose and a draw-time one poses it and discards the instance. Both end with no instance, which
    /// is why the assertion is on the pose counter rather than on the output.
    /// </remarks>
    [Test]
    public void Instances_WithAPropBehindTheCamera_DoesNotPoseItAtAll()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/props/crate.mdl", x: -5000f)];

        models.Add(props, BoxedTriangle);
        models.Instances(props, instances, frustum: LookingAlongX());

        instances.ShouldBeEmpty();
        models.Culled.ShouldBe(1);
    }

    /// <remarks>
    /// The control for the test above: the same prop in front of the camera must survive, or an
    /// implementation that culled everything would pass it. `docs/memory/instrument-bugs-outnumber-decoder-bugs.md`
    /// — "no control" is one of the four ways a test goes blind.
    /// </remarks>
    [Test]
    public void Instances_WithAPropInFrontOfTheCamera_PosesItAndDrawsIt()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f)];

        models.Add(props, BoxedTriangle);
        models.Instances(props, instances, frustum: LookingAlongX());

        instances.Count.ShouldBe(1);
        models.Culled.ShouldBe(0);
    }

    /// <remarks>
    /// **An unbuilt frustum culls nothing**, matching <see cref="ViewFrustum.Cull"/>'s own rule: the
    /// failure of drawing too much is a frame rate, and the failure of drawing nothing is a black
    /// screen that reads as a much deeper fault. Every existing caller passes no frustum.
    /// </remarks>
    [Test]
    public void Instances_WithNoFrustum_PosesEverything()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/props/crate.mdl", x: -5000f)];

        models.Add(props, BoxedTriangle);
        models.Instances(props, instances);

        instances.Count.ShouldBe(1);
        models.Culled.ShouldBe(0);
    }

    /// <remarks>
    /// **The engine collates an EMPTY leaf list to nothing** — `BuildRenderablesList` loops `m_LeafCount` times
    /// (`clientleafsystem.cpp:1822`) — so a view that lists no leaves poses nothing (B262). Only a caller with no view
    /// at all (null) keeps the old frustum-only behaviour.
    /// </remarks>
    [Test]
    public void Instances_WithAnEmptyMainLeafList_PosesNothing()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f)];

        models.Add(props, BoxedTriangle);
        models.Instances(props, instances, frustum: LookingAlongX(), views: new RenderableViews([], null, default));

        instances.ShouldBeEmpty();
        models.Culled.ShouldBe(1);
    }

    /// <remarks>
    /// **`CSkyboxView::DrawInternal` collates and draws entities in the sky room** — `BuildRenderableRenderLists`,
    /// `DrawOpaqueRenderables`, `DrawTranslucentRenderables` (`viewrender.cpp:4920-4932`) over the sky view's own leaf
    /// list. A prop the main view does not list but the sky view does is posed, and marked for the sky pass.
    /// </remarks>
    [Test]
    public void Instances_WithOnlyTheSkyViewListingItsLeaf_EmitsItForTheSkyPass()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f)];

        models.Add(props, BoxedTriangle);
        models.Instances(props, instances, frustum: LookingAlongX(), views: new RenderableViews([], [0], LookingAlongX()));

        instances.Count.ShouldBe(1);
        instances[0].InSky.ShouldBeTrue();
    }

    /// <remarks>The control: listed by the main view alone, it is the main view's, and carries its collated bucket.</remarks>
    [Test]
    public void Instances_WithTheMainViewListingItsLeaf_EmitsItForTheMainPassWithItsBucket()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f)];

        models.Add(props, BoxedTriangle);
        models.Instances(props, instances, frustum: LookingAlongX(), views: new RenderableViews([0], null, default));

        instances.Count.ShouldBe(1);
        instances[0].InSky.ShouldBeFalse();
        instances[0].SizeBucket.ShouldBe(ClientLeafSystem.BucketFor(64f));
    }

    /// <remarks>
    /// **A water view collates its own renderables** (B711): `DrawSetup` runs `BuildRenderableRenderLists` over the view's
    /// own pruned list under its own pushed frustum (`viewrender.cpp:5411-5440`). A prop only a water view lists is
    /// posed, kept out of the main view, and listed for that view.
    /// </remarks>
    [Test]
    public void Instances_WithOnlyAWaterViewListingItsLeaf_PosesItForThatViewAlone()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f)];

        models.Add(props, BoxedTriangle);
        models.Instances(
            props, instances, frustum: LookingAlongX(),
            views: new RenderableViews([], null, default, [new RenderableView([0], LookingAlongX())]));

        instances.Count.ShouldBe(1);
        instances[0].OutsideMainView.ShouldBeTrue();
        models.WaterEntries.Count.ShouldBe(1);
        models.WaterEntries[0].ShouldBe([new ViewEntry(0, 0, ClientLeafSystem.BucketFor(64f))]);
        models.Culled.ShouldBe(0);
    }

    /// <remarks>The water view's frustum is its own: one looking away lists nothing, and the main view keeps the prop.</remarks>
    [Test]
    public void Instances_WithAWaterViewLookingAway_ListsThePropForTheMainViewAlone()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f)];

        models.Add(props, BoxedTriangle);
        models.Instances(
            props, instances, frustum: LookingAlongX(),
            views: new RenderableViews([0], null, default, [new RenderableView([0], LookingAlongMinusX())]));

        instances.Count.ShouldBe(1);
        instances[0].OutsideMainView.ShouldBeFalse();
        models.WaterEntries[0].ShouldBeEmpty();
    }

    /// <remarks>
    /// **Posed once, listed by each view at its own leaf place**: `SetupBones` is idempotent within a frame, and each view's
    /// `CollateRenderablesInLeaf` files the renderable at the place in its own list (`clientleafsystem.cpp:1574`, `:1822`).
    /// </remarks>
    [Test]
    public void Instances_WithTheMainViewAndAWaterViewListingIt_PosesItOnceAtEachViewsPlace()
    {
        EntityModelSet models = new() { Tree = SplitAtZeroAboveIsLeafOne() };
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f, z: -200f)];

        models.Add(props, BoxedTriangle);
        models.Instances(
            props, instances, frustum: LookingAlongX(),
            views: new RenderableViews([0], null, default, [new RenderableView([1, 0], LookingAlongX())]));

        instances.Count.ShouldBe(1);
        instances[0].OutsideMainView.ShouldBeFalse();
        instances[0].LeafPlace.ShouldBe(0);
        models.WaterEntries[0].ShouldBe([new ViewEntry(0, 1, ClientLeafSystem.BucketFor(64f))]);
    }

    /// <remarks>
    /// **Each monitor collates its own renderables** (B711, B715): `DrawMonitors` renders a whole view from every active point
    /// camera (`viewrender.cpp:3240-3293`). A prop only the second camera lists is posed for it alone, in its entries and not
    /// the first's; with no monitor there are no entries.
    /// </remarks>
    [Test]
    public void Instances_WithOnlyTheSecondMonitorListingItsLeaf_PosesItForThatMonitorAlone()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f)];

        models.Add(props, BoxedTriangle);
        models.Instances(
            props, instances, frustum: LookingAlongX(),
            views: new RenderableViews(
                [], null, default,
                Monitors:
                [
                    new MonitorRenderableView(new RenderableView([], LookingAlongX()), 0),
                    new MonitorRenderableView(new RenderableView([0], LookingAlongX()), 0),
                ]));

        instances.Count.ShouldBe(1);
        instances[0].OutsideMainView.ShouldBeTrue();
        models.MonitorEntriesOf(instances).Count.ShouldBe(2);
        models.MonitorEntriesOf(instances)[0].ShouldBeEmpty("the first camera lists no leaf of it");
        models.MonitorEntriesOf(instances)[1].ShouldBe([new ViewEntry(0, 0, ClientLeafSystem.BucketFor(64f))]);

        models.Instances(props, instances, frustum: LookingAlongX(), views: new RenderableViews([0], null, default));

        models.MonitorEntriesOf(instances).ShouldBeEmpty("no monitor view this frame");
    }

    /// <remarks>
    /// **A static prop fades from each view's own origin** (B711): `UpdateRenderablesOpacity` runs in every view's
    /// `SetupRenderablesList` (`viewrender.cpp:3470-3491`), `ComputePropOpacity( origin )` with that view's origin, so a water
    /// view's entry carries the alpha measured from its eye. Fade 100 to 300 units: the main eye at 200 units gives 159, the
    /// water eye at 50 units, inside the start, gives 255.
    /// </remarks>
    [Test]
    public void Instances_AStaticPropAWaterViewSeesNearer_TakesThatViewsFadeInItsEntry()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp[] props =
        [
            new(
                PropModels.FirstStaticPropEntityIndex,
                "models/props/crate.mdl",
                SceneModelKind.Studio,
                new ScenePose { X = 200f },
                ClassName: "prop_static",
                StaticFade: StaticPropFade.For(StaticPropFade.FadesFlag, 100f, 300f)),
        ];

        models.Add(props, BoxedTriangle);
        models.Instances(
            props, instances, frustum: LookingAlongX(),
            views: new RenderableViews([0], null, default, [new RenderableView([0], LookingAlongX(), Origin: (150f, 0f, 0f))]));

        instances.ShouldHaveSingleItem().Alpha.ShouldBe(159);
        models.WaterEntries[0].ShouldHaveSingleItem().Alpha.ShouldBe(255);
    }

    /// <remarks>
    /// **The sky view fades its static props from its own origin**: `CSkyboxView::DrawInternal` runs `BuildWorldRenderLists`
    /// with entities (`viewrender.cpp:4920`), whose `UpdateRenderablesOpacity` takes the sky view's origin (`:3470-3491`).
    /// </remarks>
    [Test]
    public void Instances_AStaticPropTheSkyViewSees_FadesFromTheSkyOrigin()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp[] props =
        [
            new(
                PropModels.FirstStaticPropEntityIndex,
                "models/props/crate.mdl",
                SceneModelKind.Studio,
                new ScenePose { X = 200f },
                ClassName: "prop_static",
                StaticFade: StaticPropFade.For(StaticPropFade.FadesFlag, 100f, 300f)),
        ];

        models.Add(props, BoxedTriangle);
        models.Instances(
            props, instances, frustum: LookingAlongX(),
            views: new RenderableViews([], [0], LookingAlongX(), SkyOrigin: (150f, 0f, 0f)));

        instances.ShouldHaveSingleItem().InSky.ShouldBeTrue();
        instances[0].Alpha.ShouldBe(255, "50 units from the sky eye, where the main eye's 200 gives 159");
    }

    /// <remarks>
    /// An entity's blend is each view's own (B716): `ComputeTranslucentRenderLeaf` computes it per view
    /// (`clientleafsystem.cpp:1403-1436`). With no fade band and normal rendering it is full, 255. Before B716 this asserted
    /// null, the instance's main-view blend, which was the divergence.
    /// </remarks>
    [Test]
    public void Instances_AnEntityAWaterViewSees_CarriesTheViewsOwnBlend()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp[] props = [Prop("models/props/crate.mdl", x: 200f)];

        models.Add(props, BoxedTriangle);
        models.Instances(
            props, instances, frustum: LookingAlongX(),
            views: new RenderableViews([0], null, default, [new RenderableView([0], LookingAlongX(), Origin: (150f, 0f, 0f))]));

        models.WaterEntries[0].ShouldHaveSingleItem().Alpha.ShouldBe(255);
    }

    /// <summary>A frustum looking down −X from the origin.</summary>
    private static ViewFrustum LookingAlongMinusX() =>
        ViewFrustum.Perspective(
            origin: (0f, 0f, 0f),
            forward: (-1f, 0f, 0f),
            right: (0f, 1f, 0f),
            up: (0f, 0f, 1f),
            nearZ: 1f,
            farZ: 10000f,
            fovX: 90f,
            fovY: 60f);

    /// <remarks>
    /// **The visibility half of the cull, the one the engine leads with** (B254).
    /// `CClientLeafSystem::BuildRenderablesList` (`clientleafsystem.cpp:1813`) iterates only the
    /// visible leaf list, so a renderable whose leaves are all outside it never reaches
    /// `CollateRenderablesInLeaf` and therefore never `SetupBones` — even when it is squarely inside
    /// the view cone. The prop here is in front of the camera and in a leaf the world cull rejected.
    /// </remarks>
    [Test]
    public void Instances_WithAPropInFrontButInNoVisibleLeaf_DoesNotPoseIt()
    {
        EntityModelSet models = new() { Tree = SplitAtZeroAboveIsLeafOne() };
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f, z: 100f)];

        models.Add(props, BoxedTriangle);
        // The world cull listed leaf 0 alone (B262: a leaf list, where it was a visible-by-leaf flag set).
        models.Instances(props, instances, frustum: LookingAlongX(), views: new RenderableViews([0], null, default));

        instances.ShouldBeEmpty();
        models.CulledByVisibility.ShouldBe(1);
    }

    /// <remarks>
    /// The control: the same prop in the visible leaf is posed, so the test above cannot pass by a
    /// tree or a set that rejects everything.
    /// </remarks>
    [Test]
    public void Instances_WithAPropInFrontAndInAVisibleLeaf_PosesIt()
    {
        EntityModelSet models = new() { Tree = SplitAtZeroAboveIsLeafOne() };
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop("models/props/crate.mdl", x: 500f, z: -200f)];

        models.Add(props, BoxedTriangle);
        models.Instances(props, instances, frustum: LookingAlongX(), views: new RenderableViews([0], null, default));

        instances.Count.ShouldBe(1);
        models.CulledByVisibility.ShouldBe(0);
    }

    /// <summary>One node splitting on z = 0: leaf 1 above, leaf 0 below, both empty space with real bounds.</summary>
    /// <remarks>
    /// **Bounds and contents on the node and both leaves, because the engine's leaf walk reads them** (B262):
    /// <c>EnumerateLeavesInBox</c> (engine.dll <c>0x1800dd690</c>) tests each node's and leaf's own box before it
    /// descends or files, and skips a leaf whose contents are solid. A tree of planes alone has no boxes to overlap,
    /// so every renderable would be filed nowhere and the control would collate nothing.
    /// </remarks>
    internal static BspLeafTree SplitAtZeroAboveIsLeafOne()
    {
        const short Reach = 4096;

        byte[] plane = new byte[20];

        BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(8), 1f);

        // dnode_t: planenum, children[2], mins short[3] at 12, maxs short[3] at 18.
        byte[] node = new byte[32];

        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(4), -2);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(8), -1);
        WriteBox(node.AsSpan(12), (-Reach, -Reach, -Reach), (Reach, Reach, Reach));

        // dleaf_t (version 1, 32 bytes): contents 0 (empty), mins short[3] at 8, maxs short[3] at 14.
        byte[] leaves = new byte[64];

        WriteBox(leaves.AsSpan(8), (-Reach, -Reach, -Reach), (Reach, Reach, 0));
        WriteBox(leaves.AsSpan(32 + 8), (-Reach, -Reach, 0), (Reach, Reach, Reach));

        return BspLeafTree.FromLumps(node, plane, leaves);
    }

    private static void WriteBox(Span<byte> at, (short X, short Y, short Z) min, (short X, short Y, short Z) max)
    {
        BinaryPrimitives.WriteInt16LittleEndian(at, min.X);
        BinaryPrimitives.WriteInt16LittleEndian(at[2..], min.Y);
        BinaryPrimitives.WriteInt16LittleEndian(at[4..], min.Z);
        BinaryPrimitives.WriteInt16LittleEndian(at[6..], max.X);
        BinaryPrimitives.WriteInt16LittleEndian(at[8..], max.Y);
        BinaryPrimitives.WriteInt16LittleEndian(at[10..], max.Z);
    }

    private static SceneProp Prop(
        string model,
        float x = 0f,
        float y = 0f,
        float z = 0f,
        float yaw = 0f,
        int entity = 1,
        int? attachedTo = null) =>
        new(
            entity,
            model,
            SceneMath.Classify(model),
            new ScenePose { X = x, Y = y, Z = z, Yaw = yaw },
            attachedTo);
}
