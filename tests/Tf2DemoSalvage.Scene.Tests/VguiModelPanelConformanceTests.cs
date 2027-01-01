using System;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// <c>CPotteryWheelPanel</c> (<see cref="VguiPotteryWheelPanel"/>), <c>CMDLPanel</c> (<see cref="VguiMdlPanel"/>)
/// and <c>CBaseModelPanel</c> (<see cref="VguiBaseModelPanel"/>).
/// </summary>
public sealed class VguiModelPanelConformanceTests
{
    private const int ScreenTall = 1080;

    /// <remarks>
    /// `CBaseModelPanel::FindSequenceFromActivity` (basemodel_panel.cpp:229-244) walks `CStudioHdr::GetNumSeq()`, the
    /// VIRTUAL model's sequences: a TF2 class model's own table is `ref` and `ragdoll`, and `ACT_MP_STAND_PRIMARY` lives in
    /// the included `*_animations.mdl`. Reading the root group alone left the HUD's class portrait in its reference pose,
    /// weapon at its side (2026-10-17, against TF2's capture on cp_process_f12).
    /// </remarks>
    [Test]
    public void FindSequenceFromActivity_AnActivityInAnIncludedModel_IsItsMergedSequence()
    {
        static StudioSequence Sequence(string label, string activity) =>
            new(Animation: 0, Flags: 0, Label: label, Blend: null, Activity: activity, ActivityWeight: 1);

        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
        [
            (0, [Sequence("ref", ""), Sequence("ragdoll", "ACT_DIERAGDOLL")]),
            (1, [Sequence("stand_melee", "ACT_MP_STAND_MELEE"), Sequence("stand_primary", "ACT_MP_STAND_PRIMARY")]),
        ];
        PropModels.SkinnedModel model = new(
            Bones: [], Models: [[]], Sequences: StudioSequenceTable.Merge(groups), Groups: groups, PoseParameters: [], MasterPose: []);

        int found = new ActivityProbe().Find(model, "act_mp_stand_primary");

        found.ShouldBe(model.SequenceByLabel("stand_primary"));
        found.ShouldBeGreaterThan(1, "the root's two come first, so the included one is past them");
    }

    private sealed class ActivityProbe() : VguiBaseModelPanel(null, null, Cache.None)
    {
        public int Find(PropModels.SkinnedModel model, string activity) => Visible ? FindSequenceFromActivity(model, activity) : -2;
    }

    [Test]
    public void Ambient_ANewPanel_IsPoint4OnEveryFaceLikeCreateDefaultLights()
    {
        // `CreateDefaultLights` (potterywheelpanel.cpp:316-321): `m_vecAmbientCube[i].Init(0.4f, 0.4f, 0.4f, 1.0f)`
        // for all six faces.
        VguiMdlPanel panel = new(null, "model", Cache.None);

        panel.Ambient.PositiveX.ShouldBe((0.4f, 0.4f, 0.4f));
        panel.Ambient.NegativeX.ShouldBe((0.4f, 0.4f, 0.4f));
        panel.Ambient.PositiveY.ShouldBe((0.4f, 0.4f, 0.4f));
        panel.Ambient.NegativeY.ShouldBe((0.4f, 0.4f, 0.4f));
        panel.Ambient.PositiveZ.ShouldBe((0.4f, 0.4f, 0.4f));
        panel.Ambient.NegativeZ.ShouldBe((0.4f, 0.4f, 0.4f));
    }

    [Test]
    public void Sun_ANewPanel_IsOneWhiteLightPointingStraightDown()
    {
        // `CreateDefaultLights` (potterywheelpanel.cpp:325-327): `MATERIAL_LIGHT_DIRECTIONAL`, colour
        // (1, 1, 1), direction (0, 0, -1).
        VguiMdlPanel panel = new(null, "model", Cache.None);

        panel.Sun.ShouldBe(new SunLight(1f, 1f, 1f, 0f, 0f, -1f));
    }

    [Test]
    public void Camera_ANewPanel_MatchesThePotteryWheelPanelConstructor()
    {
        // potterywheelpanel.cpp:250-252.
        VguiPotteryWheelPanel.NearZ.ShouldBe(3f);
        VguiPotteryWheelPanel.FarZ.ShouldBe(16384f * 1.73205080757f);

        VguiMdlPanel panel = new(null, "model", Cache.None);

        panel.FieldOfView.ShouldBe(30f);
    }

    [Test]
    public void ParseLightsFromKV_ADirectionalEntry_ReplacesTheSun()
    {
        // `ParseLightsFromKV` (potterywheelpanel.cpp:392-413): the first `directional` entry's colour and
        // (normalised) direction become the light.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree lights = Resource("""
            lights
            {
                "light1"
                {
                    "name" "directional"
                    "color" "1 0 0"
                    "direction" "0 3 4"
                }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(lights);

        panel.Sun!.Value.Red.ShouldBe(1f);
        panel.Sun.Value.Green.ShouldBe(0f);
        panel.Sun.Value.Blue.ShouldBe(0f);
        panel.Sun.Value.DirectionX.ShouldBe(0f);
        panel.Sun.Value.DirectionY.ShouldBe(0.6f, 0.0001f);
        panel.Sun.Value.DirectionZ.ShouldBe(0.8f, 0.0001f);
    }

    [Test]
    public void ParseLightsFromKV_ASecondDirectionalEntry_BecomesADirectionalLocalLight()
    {
        // Every `m_Lights` entry is sent (potterywheelpanel.cpp:723-731); the second directional one is `InitDirectional`'s
        // (lightdesc.h:131): attenuation (1, 0, 0), no range, lighting along its direction.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree lights = Resource("""
            lights
            {
                "l1" { "name" "directional" "color" "1 0 0" "direction" "0 0 -1" }
                "l2" { "name" "directional" "color" "0 0.5 0" "direction" "0 3 4" }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(lights);

        panel.Sun!.Value.Red.ShouldBe(1f, "the first stays the model's own");
        LocalLight second = panel.Locals.ShouldHaveSingleItem();
        (second.Directional, second.Spot, second.Green, second.Constant, second.Range).ShouldBe((true, false, 0.5f, 1f, 0f));
        second.Direction.Y.ShouldBe(0.6f, 0.0001f);
        second.Direction.Z.ShouldBe(0.8f, 0.0001f);
    }

    [Test]
    public void ParseLightsFromKV_NoDirectionalEntry_ClearsTheSunRatherThanKeepingTheOldOne()
    {
        // Valve's own list REPLACES itself wholesale every parse — `m_nLightCount = nLightCount` runs
        // unconditionally at the end of `ParseLightsFromKV` (potterywheelpanel.cpp:459), even when the block named
        // no directional light. Leaving the panel's previous Sun standing would be the opposite of what a
        // point-only or empty `lights` block does in the engine.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree pointOnly = Resource("""
            lights
            {
                "light1"
                {
                    "name" "point"
                    "color" "1 1 1"
                    "origin" "0 0 100"
                    "attenuation" "1 0 0"
                }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(pointOnly);

        panel.Sun.ShouldBeNull();
        panel.Locals.Count.ShouldBe(1);
    }

    [Test]
    public void ParseLightsFromKV_APointEntry_BecomesALocalLightWithOriginColourAttenuationAndRange()
    {
        // potterywheelpanel.cpp:415-429: InitPoint(origin, color) then the point overrides.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree lights = Resource("""
            lights
            {
                "light1"
                {
                    "name" "point"
                    "color" "1 0.5 0.25"
                    "origin" "10 20 30"
                    "attenuation" "0 1 0.5"
                    "maxDistance" "512"
                }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(lights);

        panel.Locals.Count.ShouldBe(1);
        LocalLight local = panel.Locals[0];
        local.X.ShouldBe(10f);
        local.Y.ShouldBe(20f);
        local.Z.ShouldBe(30f);
        local.Red.ShouldBe(1f);
        local.Green.ShouldBe(0.5f);
        local.Blue.ShouldBe(0.25f);
        local.Constant.ShouldBe(0f);
        local.Linear.ShouldBe(1f);
        local.Quadratic.ShouldBe(0.5f);
        local.Range.ShouldBe(512f);
        local.Spot.ShouldBeFalse();
    }

    [Test]
    public void ParseLightsFromKV_AllZeroAttenuation_NormalisesToConstantOne()
    {
        // Not read from ParseLightsFromKV itself — a guard this project adds so the shared LocalLight shader path
        // does not divide by an all-zero denominator, matching the guard its OTHER producer (BSP world lights)
        // already has.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree lights = Resource("""
            lights
            {
                "light1" { "name" "point" "color" "1 1 1" "origin" "0 0 0" "attenuation" "0 0 0" }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(lights);

        panel.Locals[0].Constant.ShouldBe(1f);
        panel.Locals[0].Linear.ShouldBe(0f);
        panel.Locals[0].Quadratic.ShouldBe(0f);
    }

    [Test]
    public void ParseLightsFromKV_ASpotEntry_BecomesALocalLightWithConesAndExponent()
    {
        // potterywheelpanel.cpp:431-451: InitSpot, then direction/attenuation/maxDistance/exponent overrides.
        // inner_cone_angle/outer_cone_angle are read as RADIANS straight into GetFloat with no conversion
        // (lightdesc.h:71-72's own contract for InitSpot's boundary parameters) — 0 and PI/2 here so the cosines
        // are the easy, exact 1 and 0.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree lights = Resource($$"""
            lights
            {
                "light1"
                {
                    "name" "spot"
                    "color" "1 1 1"
                    "origin" "0 0 50"
                    "attenuation" "1 0 0"
                    "maxDistance" "256"
                    "direction" "0 0 -1"
                    "inner_cone_angle" "0"
                    "outer_cone_angle" "{{MathF.PI / 2}}"
                    "exponent" "3"
                }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(lights);

        panel.Locals.Count.ShouldBe(1);
        LocalLight local = panel.Locals[0];
        local.Spot.ShouldBeTrue();
        local.Z.ShouldBe(50f);
        local.Range.ShouldBe(256f);
        local.Direction.Z.ShouldBe(-1f);
        local.SpotInner.ShouldBe(1f, 0.0001f);
        local.SpotOuter.ShouldBe(0f, 0.0001f);
        local.SpotExponent.ShouldBe(3f);
    }

    [Test]
    public void ParseLightsFromKV_MoreThanFourNonDirectionalEntries_StopsAtMaximumLocalLights()
    {
        // `Assert( nLightCount < MAX_LIGHT_COUNT ); if ( nLightCount >= MAX_LIGHT_COUNT ) break;`
        // (potterywheelpanel.cpp:397-399) — the loop stops outright, so a fifth entry (here a directional one,
        // to prove the break is unconditional and not just "stop reading point/spot") is never reached either.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree lights = Resource("""
            lights
            {
                "l1" { "name" "point" "color" "1 1 1" "origin" "0 0 0" "attenuation" "1 0 0" }
                "l2" { "name" "point" "color" "1 1 1" "origin" "1 0 0" "attenuation" "1 0 0" }
                "l3" { "name" "point" "color" "1 1 1" "origin" "2 0 0" "attenuation" "1 0 0" }
                "l4" { "name" "point" "color" "1 1 1" "origin" "3 0 0" "attenuation" "1 0 0" }
                "l5" { "name" "directional" "color" "1 1 1" "direction" "0 0 -1" }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(lights);

        panel.Locals.Count.ShouldBe(4);
        panel.Sun.ShouldBeNull();
    }

    [Test]
    public void ParseLightsFromKV_ADirectionalEntryAmongFourLocals_CountsTowardTheSharedLimit()
    {
        // `nLightCount` is ONE counter shared by every kind (potterywheelpanel.cpp:394-459) — a directional entry
        // among four point lights must count toward the same MAX_LIGHT_COUNT limit, not a separate one. Ordered so
        // this fails if directional entries were (wrongly) exempted from the count: a fifth point light placed
        // AFTER the directional one would only be dropped if the directional entry consumed a slot.
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree lights = Resource("""
            lights
            {
                "l1" { "name" "directional" "color" "1 1 1" "direction" "0 0 -1" }
                "l2" { "name" "point" "color" "1 1 1" "origin" "0 0 0" "attenuation" "1 0 0" }
                "l3" { "name" "point" "color" "1 1 1" "origin" "1 0 0" "attenuation" "1 0 0" }
                "l4" { "name" "point" "color" "1 1 1" "origin" "2 0 0" "attenuation" "1 0 0" }
                "l5" { "name" "point" "color" "1 1 1" "origin" "3 0 0" "attenuation" "1 0 0" }
            }
            """).Find("lights")!;

        panel.ParseLightsFromKV(lights);

        // One directional (slot 1) plus three points (slots 2-4) is the four MAX_LIGHT_COUNT allows; the fourth
        // point light (l5) never gets read.
        panel.Sun.ShouldNotBeNull();
        panel.Locals.Count.ShouldBe(3);
    }

    /// <remarks>
    /// **A CMDL panel loads its models in the call** (B779 review 15 follow-up): `CMDLPanel::SetMDL` and `SetMergeMDL` take
    /// their handle from `vgui::MDLCache()->FindMDL( pMDLName )` (mdlpanel.cpp:185, :868), the merge reads its header
    /// through it at once (`GetStudioHdr`, :857), and the draw reads the header again (imdlcache.h:116-126). Here nothing
    /// is loaded until the panel asks: the paint draws the root and the merge. The control: nothing was loaded before.
    /// </remarks>
    [Test]
    public void Paint_ARootAndAMergeNothingLoaded_LoadsAndDrawsBoth()
    {
        LoadOnAskCache cache = new(SyntheticSkinnedModel.WithBones("root"));
        VguiMdlPanel panel = new(null, "model", cache) { Wide = 100, Tall = 100 };
        RecordingModelSurface surface = new();

        cache.Loaded.ShouldBeEmpty("the control");
        panel.SetMDL("models/player/demo.mdl");
        panel.SetMergeMDL("models/weapons/c_models/c_stickybomb_launcher.mdl");
        panel.Paint(surface, Context());

        surface.Draws.ShouldHaveSingleItem().Models.Count.ShouldBe(2);
    }

    /// <remarks>
    /// **A merge model is loaded at once** (B779 review 16 item 3): `SetMergeMDL( pMDLName )` takes the handle from
    /// `FindMDL` (mdlpanel.cpp:868) and the handle overload reads its header at once
    /// (`new CStudioHdr( m_MDL.GetStudioHdr(), … )`, :857). The control: before the call the merge was not loaded.
    /// </remarks>
    [Test]
    public void SetMergeMDL_AModelNothingLoaded_LoadsItAtOnce()
    {
        const string merge = "models/weapons/c_models/c_stickybomb_launcher.mdl";
        LoadOnAskCache cache = new(SyntheticSkinnedModel.WithBones("root"));
        VguiMdlPanel panel = new(null, "model", cache);

        panel.SetMDL("models/player/demo.mdl");
        cache.Loaded.ShouldNotContain(merge, "the control");

        panel.SetMergeMDL(merge).ShouldNotBeNull();

        cache.Loaded.ShouldContain(merge);
    }

    /// <remarks>
    /// **A read in the gap between levels does not decide the next level's root** (B779 review 20 item 5): after a level's end
    /// the panel's root is undecided (review 18), and a read before the next map binds its loader would decide it invalid
    /// for the whole level. The verdict is the bound loader's: binding the next one (`EntityModelSet.Geometry`) makes the
    /// root decided again by the next read. Here a level, its end (`ForgetLevel`, the set's `LevelShutdown`, no loader), a
    /// read in the gap, the next map's loader, a read. The control: the gap's read found no root.
    /// </remarks>
    [Test]
    public void ModelName_ReadBetweenALevelsEndAndTheNextLoader_IsDecidedAgainByTheBoundLoader()
    {
        const string root = "models/player/demo.mdl";
        PropModels.ModelFrames frames = new(
            [[new PropVertex(0f, 0f, 0f, 0f, 0f, MaterialIndex: 1) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) }]],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"));
        EntityModelSet models = new() { Geometry = path => path == root ? frames : null };
        VguiMdlPanel panel = new(null, "model", models);

        panel.SetMDL(root);
        panel.ForgetLevel();
        models.LevelShutdown();
        models.Geometry = EntityModelSet.NoGeometry;
        panel.ModelName.ShouldBeNull("the control: the gap's read finds nothing");

        models.Geometry = path => path == root ? frames : null;

        panel.ModelName.ShouldBe(root);
    }

    /// <remarks>
    /// **A root that fails at `SetMDL` stays invalid** (B779 review 17 item 4): `SetMDL( pMDLName )` decides once —
    /// `FindMDL`, then an error model is `MDLHANDLE_INVALID` (mdlpanel.cpp:185-190) — and the draw (:417), the merge
    /// (:836-837) and the header read the handle, never the name again. So a model that becomes loadable later is not drawn
    /// and takes no merge until the next `SetMDL`. The controls: the model does load now, and a fresh `SetMDL` takes it.
    /// </remarks>
    [Test]
    public void SetMDL_ARootThatFailsToLoad_StaysInvalidWhenItLaterCould()
    {
        const string root = "models/player/demo.mdl";
        LoadOnAskCache cache = new(SyntheticSkinnedModel.WithBones("root")) { Available = false };
        VguiMdlPanel panel = new(null, "model", cache) { Wide = 100, Tall = 100 };
        RecordingModelSurface surface = new();

        panel.SetMDL(root);
        cache.Available = true;
        cache.LoadMdl(root).ShouldNotBeNull("the control: the model loads now");

        panel.Paint(surface, Context());
        surface.Draws.ShouldBeEmpty();
        panel.SetMergeMDL("models/weapons/c_models/c_scattergun.mdl").ShouldBeNull();

        panel.SetMDL(root);
        panel.SetMergeMDL("models/weapons/c_models/c_scattergun.mdl").ShouldNotBeNull("the control: a fresh SetMDL takes it");
        panel.Paint(surface, Context());
        surface.Draws.ShouldHaveSingleItem("the control: and draws it");
    }

    /// <remarks>
    /// **A merge onto a root that is an error model is refused** (B779 review 16 item 3): `SetMDL( pMDLName )` makes an
    /// error model `MDLHANDLE_INVALID` (mdlpanel.cpp:187-190), and `SetMergeMDL` refuses with no valid root (:836-837). The
    /// root here names a model that does not load. The control: a root that loads takes the same merge.
    /// </remarks>
    [Test]
    public void SetMergeMDL_ARootThatDoesNotLoad_IsRefused()
    {
        VguiMdlPanel failed = new(null, "model", Cache.None);
        VguiMdlPanel loaded = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithBones("root")));

        loaded.SetMDL("models/player/demo.mdl");
        loaded.SetMergeMDL("models/weapons/c_models/c_scattergun.mdl").ShouldNotBeNull("the control");

        failed.SetMDL("models/player/missing.mdl");

        failed.SetMergeMDL("models/weapons/c_models/c_scattergun.mdl").ShouldBeNull();
        failed.MergeMdls.ShouldBeEmpty();
    }

    [Test]
    public void Paint_WithLocalLights_CarriesThemOnEveryModelInstance()
    {
        // Device3D.DrawPanelModels already threads `instance.Locals` through to `_world.DrawModel` for a panel's
        // models (Device3D.cs:1248/1354) — the renderer side needs no change, only that Paint actually populates it.
        VguiMdlPanel panel = new(
            null,
            "model",
            Cache.Of(path => path == "models/player/demo.mdl"
                ? SyntheticSkinnedModel.WithBones("root")
                : SyntheticSkinnedModel.WithBones("root", "muzzle")))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/demo.mdl");
        panel.SetMergeMDL("models/weapons/c_models/c_stickybomb_launcher.mdl");

        panel.ParseLightsFromKV(Resource("""
            lights
            {
                "light1" { "name" "point" "color" "1 1 1" "origin" "0 0 0" "attenuation" "1 0 0" }
            }
            """).Find("lights")!);

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        surface.Draws[0].Models[0].Locals!.Count.ShouldBe(1);
        surface.Draws[0].Models[1].Locals!.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **A model panel's root model looks at the panel's camera** (B725): `m_bLookAtCamera` is true from `CMDLPanel`'s
    /// constructor (`mdlpanel.cpp:82`), so `OnPaint3D` makes the camera's position the world-space view target (:445-454).
    /// The camera at the pivot (0, 0, 0) plus the offset (50, 0, 10); the eye on the root bone at (0, 0, 10), up +z, iris
    /// scale 1: forward (1, 0, 0), right (0, −1, 0), so `$irisu` = (0, 1, 0) with offset `0.5 − (0, 0, 10) · (0, 1, 0)` = 0.5.
    /// Looking anywhere else turns it.
    /// </remarks>
    [Test]
    public void Paint_ARootModelWithAnEyeTwice_LooksAtThePanelCameraIntoOneKeptFace()
    {
        PropModels.ModelFrames frames = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Eyeballs = [new StudioEyeball(0, (0f, 0f, 10f), 0f, 0.5f, (0f, 0f, 1f), (1f, 0f, 0f), 1f)],
        };

        VguiMdlPanel panel = new(null, "model", new FramesCache(_ => frames))
        {
            Wide = 100,
            Tall = 100,
            CameraPivotOrigin = (0f, 0f, 0f),
            CameraPivotAngles = (0f, 0f, 0f),
            CameraOffset = (50f, 0f, 10f),
        };

        panel.SetMDL("models/player/demo.mdl");

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());
        panel.Paint(surface, Context());

        // A second paint rewrites the panel's one face rather than making another (B725 review).
        StudioFace face = surface.Draws[1].Models[0].Face.ShouldNotBeNull();
        face.ShouldBeSameAs(surface.Draws[0].Models[0].Face);

        EyeShading eye = face.Eyes[0];
        eye.IrisU.X.ShouldBe(0f, 1e-4f);
        eye.IrisU.Y.ShouldBe(1f, 1e-4f);
        eye.IrisU.W.ShouldBe(0.5f, 1e-4f);
    }

    /// <remarks>
    /// **A panel's root sets its mouth up from the flex weights its own draw computes** (B725 5f). `CMDLPanel`'s
    /// `SetupFlexWeights` is empty (`mdlpanel.h:101`), so `m_pFlexControls` keeps `CMDL::CMDL`'s zeros (TF2 `client.dll`
    /// `0x180936e20`), and `CMDL::Draw` runs the rules on them (`0x180937138-0x1809371a7`) before the mesh draw's
    /// `R_MouthSetupVertexShader` reads descriptor 0. The rule `jaw + 0.25` over a controller ranged 0.5..1: 0.25 at the
    /// zero control, where a C_BaseFlex at rest (the range's minimum) would give 0.75. The mouth's forward (1, 0, 0) on an
    /// unrotated bone, negated: (−1, 0, 0).
    /// </remarks>
    [Test]
    public void Paint_ARootModelWithTeethAndAMouth_SetsTheMouthUpAtZeroFlexControls()
    {
        PropModels.ModelFrames frames = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Mouths = [new StudioMouth(0, (1f, 0f, 0f), 0)],
            HasTeeth = true,
            Flex = new StudioFlexData(
                ["jaw"],
                [new StudioFlexController("default", "jaw", 0.5f, 1f)],
                [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, 0.25f), new StudioFlexOp(4, 0, 0f)])],
                []),
        };

        VguiMdlPanel panel = new(null, "model", new FramesCache(_ => frames)) { Wide = 100, Tall = 100 };

        panel.SetMDL("models/humans/male_07.mdl");

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        MouthShading mouth = surface.Draws[0].Models[0].Face.ShouldNotBeNull().Mouth.ShouldNotBeNull();
        mouth.IllumFactor.ShouldBe(0.25f, 1e-6f);
        mouth.Forward.X.ShouldBe(-1f, 1e-5f);
        mouth.Forward.Y.ShouldBe(0f, 1e-5f);
        mouth.Forward.Z.ShouldBe(0f, 1e-5f);
    }

    /// <remarks>
    /// **A panel's models draw their meshes flexed by the weights their draw computes** (B779). `CMDL::Draw` (TF2
    /// `client.dll` `0x180936f70`), for a model with flex descriptors (`numflexdesc`, tested at `0x180937138`), locks the
    /// studio render's weights (`0x180937173`), runs the rules on `m_pFlexControls` into them (`0x18093718b`) and draws with
    /// them (`0x1809371f2`) — with no teeth to read them. `CMDLPanel`'s `SetupFlexWeights` is empty (`mdlpanel.h:101`), so
    /// the root's controls are `CMDL::CMDL`'s zeros (`0x180936e20`), and so are a merge's (B725 5g): the rule `jaw + 0.25`
    /// over 0.5..1 gives 0.25, the vertex moves (0.5, 0, 0). A C_BaseFlex at rest would give 0.75, unflexed 0.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Paint_AModelWithAVertexFlexAndNoTeeth_DrawsItsMeshFlexedAtZeroFlexControls(bool asMerge)
    {
        PropModels.ModelFrames plain = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"));
        PropModels.ModelFrames flexed = PanelMeshFlexFixture.Flexed(plain with
        {
            Flex = new StudioFlexData(
                ["jaw"],
                [new StudioFlexController("default", "jaw", 0.5f, 1f)],
                [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, 0.25f), new StudioFlexOp(4, 0, 0f)])],
                []),
        });

        VguiMdlPanel panel = new(
            null, "model", new FramesCache(path => path.Contains("hat", StringComparison.Ordinal) == asMerge ? flexed : plain))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/demo.mdl");
        panel.SetMergeMDL("models/player/items/demo/hat.mdl");

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());
        panel.Paint(surface, Context());

        PanelMeshFlexFixture.ShouldBeFlexedBy(surface.Draws[1].Models[asMerge ? 1 : 0], 0.25f);
        surface.Draws[1].Models[asMerge ? 0 : 1].Flex.ShouldBeNull("the other has no flex");
    }

    /// <remarks>
    /// **The face reaches the list the renderer draws from** (B779 review 1 item 9): the HUD paints into a
    /// <see cref="VguiDrawList"/>, whose <see cref="VguiDrawList.Models"/> `VguiRenderer.Draw` hands one at a time to
    /// `Device3D.DrawPanelModels`, which passes each instance's `Flex` and `FlexRange` to the model draw as they stand
    /// (`Device3D.cs`, `flex: instance.Flex`). This is the production surface, not the recording one; the device call after
    /// it is read, not run (it needs a device and a desktop).
    /// </remarks>
    [Test]
    public void Paint_IntoTheDrawList_CarriesTheFlexedFaceToTheRenderersModelDraw()
    {
        PropModels.ModelFrames frames = PanelMeshFlexFixture.Flexed(new PropModels.ModelFrames(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Flex = new StudioFlexData(
                ["jaw"],
                [new StudioFlexController("default", "jaw", 0.5f, 1f)],
                [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, 0.25f), new StudioFlexOp(4, 0, 0f)])],
                []),
        });
        VguiMdlPanel panel = new(null, "model", new FramesCache(_ => frames)) { Wide = 100, Tall = 100 };
        VguiDrawList list = new(_ => (0, 0));

        panel.SetMDL("models/player/demo.mdl");
        panel.Paint(list, Context());

        PanelMeshFlexFixture.ShouldBeFlexedBy(list.Models.ShouldHaveSingleItem().Models.ShouldHaveSingleItem(), 0.25f);
    }

    /// <remarks>
    /// **A path whose model is read again draws the new model's weights** (B779 review 2 item 3): the HUD's panels outlive a
    /// level, and the next level can answer the same path with other frames — `LevelShutdown` forgets every model, and a
    /// map's pakfile is read before the install. The first frames' rule is `jaw + 0.25` (the vertex 0.5 at zero controls),
    /// the second's `jaw + 0.5` (1.0).
    /// </remarks>
    [Test]
    public void Paint_ThePathAnsweredWithNewFrames_DrawsTheNewFramesWeights()
    {
        PropModels.ModelFrames first = Constant(0.25f);
        PropModels.ModelFrames current = first;
        VguiMdlPanel panel = new(null, "model", new FramesCache(_ => current)) { Wide = 100, Tall = 100 };
        RecordingModelSurface surface = new();

        panel.SetMDL("models/player/demo.mdl");
        panel.Paint(surface, Context());
        PanelMeshFlexFixture.ShouldBeFlexedBy(surface.Draws[0].Models[0], 0.25f);
        Animation.Animating.AnimatingEntity firstEntity = panel.KeptEntity("models/player/demo.mdl").ShouldNotBeNull();

        current = Constant(0.5f);
        panel.Paint(surface, Context());
        PanelMeshFlexFixture.ShouldBeFlexedBy(surface.Draws[1].Models[0], 0.5f);

        // Posed on a skeleton the new frames made, as the weights and the face are keyed on them (review 7 item 2).
        panel.KeptEntity("models/player/demo.mdl").ShouldNotBeSameAs(firstEntity);

        static PropModels.ModelFrames Constant(float constant) => PanelMeshFlexFixture.Flexed(new PropModels.ModelFrames(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Flex = new StudioFlexData(
                ["jaw"],
                [new StudioFlexController("default", "jaw", 0.5f, 1f)],
                [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, constant), new StudioFlexOp(4, 0, 0f)])],
                []),
        });
    }

    /// <remarks>
    /// **A root switched to another model draws the new model's face** (B779 review 1, Gemini): the root CMDL keeps its
    /// face across `SetMDL`, and here both models answer the same packed order and both draw at the zero-control weight
    /// 0.25, so neither the order nor the weights tell them apart. The first model's ramp starts at 0 (0.25, the vertex
    /// 0.5); the second's at −0.5 (0.75, the vertex 1.5).
    /// </remarks>
    [Test]
    public void Paint_ARootSwitchedToAnotherModelWithEqualWeightsAndOrder_DrawsTheNewModelsFace()
    {
        PropModels.ModelFrames plain = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Flex = new StudioFlexData(
                ["jaw"],
                [new StudioFlexController("default", "jaw", 0.5f, 1f)],
                [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, 0.25f), new StudioFlexOp(4, 0, 0f)])],
                []),
        };
        PropModels.ModelFrames first = PanelMeshFlexFixture.Flexed(plain);
        PropModels.ModelFrames second = PanelMeshFlexFixture.Flexed(plain, target0: -0.5f);

        VguiMdlPanel panel = new(
            null, "model", new FramesCache(path => path.Contains("second", StringComparison.Ordinal) ? second : first))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/first.mdl");
        RecordingModelSurface surface = new();
        panel.Paint(surface, Context());
        PanelMeshFlexFixture.ShouldBeFlexedBy(surface.Draws[0].Models[0], 0.25f);

        panel.SetMDL("models/player/second.mdl");
        panel.Paint(surface, Context());
        PanelMeshFlexFixture.ShouldBeFlexedBy(surface.Draws[1].Models[0], 0.75f);
    }

    /// <remarks>
    /// **A model only a panel draws is flexed through the production cache on its first paint** (B779; review 15 follow-up):
    /// no world prop wears it and nothing precaches it, so the set packs it when the panel reads it (`FindMDL`/`GetStudioHdr`,
    /// mdlpanel.cpp:185, imdlcache.h:116-126) — with its packed order, before the same paint's draw spreads the face over it.
    /// The set packs the two corners in order, [0, 1], so the moved vertex 1 is slot 1, where the fixture's own order puts
    /// it in slot 0: the face follows the set's packing. The zero-control weight 0.25 moves it (0.5, 0, 0) in the first
    /// paint's draw list. *Not seen here*: the device — that the frame uploads what the paint packed before it draws is
    /// `FramePresenterHudTests.BuildOverlay_AModelThePaintPacked_IsUploadedBeforeTheOverlayReturns` (review 16). The
    /// control: nothing packed it before the panel.
    /// </remarks>
    [Test]
    public void Paint_APanelOnlyModelNothingPacked_PacksItAndFlexesTheFirstDrawOverItsOrder()
    {
        const string path = "models/vgui/panel_only.mdl";
        PropModels.ModelFrames frames = PanelMeshFlexFixture.Flexed(new PropModels.ModelFrames(
            [
                new PropVertex[]
                {
                    new(0f, 0f, 0f, 0f, 0f, MaterialIndex: 7) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) },
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 5) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) },
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Flex = new StudioFlexData(
                ["jaw"],
                [new StudioFlexController("default", "jaw", 0.5f, 1f)],
                [new StudioFlexRule(0, [new StudioFlexOp(2, 0, 0f), new StudioFlexOp(1, 0, 0.25f), new StudioFlexOp(4, 0, 0f)])],
                []),
        });

        EntityModelSet models = new() { Geometry = requested => requested == path ? frames : null };
        models.PackedOrder(path).ShouldBeNull("the control: nothing packed it before the panel");

        VguiMdlPanel panel = new(null, "model", models) { Wide = 100, Tall = 100 };
        panel.SetMDL(path);

        RecordingModelSurface surface = new();
        panel.Paint(surface, Context());

        models.PackedOrder(path).ShouldBe([0, 1], "packed by the panel's own load, with its order");
        ModelInstance drawn = surface.Draws.ShouldHaveSingleItem().Models[0];
        float[] face = drawn.Flex.ShouldNotBeNull("CMDL::Draw flexes a model with flex descriptors");
        face.ShouldBe([0f, 0f, 0f, 0f, 0f, 0f, 0.5f, 0f, 0f, 0f, 0f, 0.25f], 1e-5f);
        drawn.FlexRange.ShouldBe(new FlexSlots(1, 1));
    }

    /// <remarks>
    /// **A merge model's eyes look at the world origin** (B725 5g). A merge CMDL keeps its constructor's
    /// `m_vecViewTarget` (0, 0, 0) and `m_bWorldSpaceViewTarget` false (`CMDL::CMDL`, TF2 `client.dll` `0x180936e20`), so
    /// `CMDL::Draw` transforms the target by the `rootToWorld` it is handed (`0x1809370e3`), the merge's identity
    /// `m_MDLToWorld` (`SetMergeMDL`, `mdlpanel.cpp:853`, drawn at :499): the world origin, unclamped. The merge's eye at
    /// (10, 0, 0), up +z, iris scale 1: forward (−1, 0, 0), right = forward × up = (0, 1, 0), `$irisu` = −right = (0, −1, 0),
    /// offset 0.5. Looking at the panel camera (50, 0, 10) instead would give (0, 1, 0).
    /// </remarks>
    [Test]
    public void Paint_AMergeModelWithAnEye_LooksAtTheWorldOrigin()
    {
        PropModels.ModelFrames root = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"));
        PropModels.ModelFrames merge = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Eyeballs = [new StudioEyeball(0, (10f, 0f, 0f), 0f, 0.5f, (0f, 0f, 1f), (1f, 0f, 0f), 1f)],
        };

        VguiMdlPanel panel = new(null, "model", new FramesCache(path => path.Contains("hat", StringComparison.Ordinal) ? merge : root))
        {
            Wide = 100,
            Tall = 100,
            CameraPivotOrigin = (0f, 0f, 0f),
            CameraPivotAngles = (0f, 0f, 0f),
            CameraOffset = (50f, 0f, 10f),
        };

        panel.SetMDL("models/player/demo.mdl");
        panel.SetMergeMDL("models/player/items/demo/hat.mdl");

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        surface.Draws[0].Models[0].Face.ShouldBeNull("the root has no eyes and no mouth");

        EyeShading eye = surface.Draws[0].Models[1].Face.ShouldNotBeNull().Eyes[0];
        eye.IrisU.X.ShouldBe(0f, 1e-4f);
        eye.IrisU.Y.ShouldBe(-1f, 1e-4f);
        eye.IrisU.W.ShouldBe(0.5f, 1e-4f);
    }

    /// <remarks>
    /// **Every CMDL draw sets the render context's one view target, eyes or none** (B725 5d): `CMDL::Draw` calls
    /// `SetEyeViewTarget` before it draws (TF2 `client.dll` `0x1809370f4-0x180937108`), with the root's world-space camera
    /// position (`mdlpanel.cpp:445-454`) and then each merge's origin carried by its identity matrix. So after the paint the
    /// shared target is the camera, (50, 0, 10), or with a merge model drawn after the root, (0, 0, 0).
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Paint_EachCmdlDraw_SetsTheSharedViewTargetAndTheLastDrawnWins(bool merged)
    {
        PropModels.ModelFrames frames = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"));
        FramesCache cache = new(_ => frames);

        VguiMdlPanel panel = new(null, "model", cache)
        {
            Wide = 100,
            Tall = 100,
            CameraPivotOrigin = (0f, 0f, 0f),
            CameraPivotAngles = (0f, 0f, 0f),
            CameraOffset = (50f, 0f, 10f),
        };

        panel.SetMDL("models/player/demo.mdl");

        if (merged)
        {
            panel.SetMergeMDL("models/player/items/demo/hat.mdl");
        }

        cache.ViewTarget.Target = (7f, 7f, 7f);
        panel.Paint(new RecordingModelSurface(), Context());

        (float X, float Y, float Z) target = cache.ViewTarget.Target;
        target.X.ShouldBe(merged ? 0f : 50f, 1e-4f);
        target.Y.ShouldBe(0f, 1e-4f);
        target.Z.ShouldBe(merged ? 0f : 10f, 1e-4f);
    }

    /// <remarks>
    /// **A cache that shares no target leaves the panel its own, kept between paints** (review 1 item 5): the root's draw
    /// sets the camera position, (50, 0, 10), into the same object every paint.
    /// </remarks>
    [Test]
    public void Paint_WithACacheSharingNoTarget_WritesThePanelsOwnKeptTarget()
    {
        VguiMdlPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithBones("root")))
        {
            Wide = 100,
            Tall = 100,
            CameraPivotOrigin = (0f, 0f, 0f),
            CameraPivotAngles = (0f, 0f, 0f),
            CameraOffset = (50f, 0f, 10f),
        };

        panel.SetMDL("models/player/demo.mdl");
        StudioViewTarget own = panel.SharedViewTarget;
        own.Target = (7f, 7f, 7f);

        panel.Paint(new RecordingModelSurface(), Context());

        panel.SharedViewTarget.ShouldBeSameAs(own);
        own.Target.X.ShouldBe(50f, 1e-4f);
        own.Target.Z.ShouldBe(10f, 1e-4f);
    }

    /// <remarks>**The model set is the cache the panels share its target through** (review 1 item 5): one object.</remarks>
    [Test]
    public void ViewTarget_ThroughTheCacheInterface_IsTheModelSetsOwn()
    {
        EntityModelSet models = new();

        ((IMdlCache)models).ViewTarget.ShouldBeSameAs(models.ViewTarget);
    }

    /// <remarks>
    /// **Clearing the merge models drops their faces** (review 1 item 6): `ClearMergeMDLs` empties `m_aMergeMDLs`
    /// (mdlpanel.cpp:948-962); the faces kept for them must go too, or a panel re-dressed every frame keeps one per old merge.
    /// Three rounds of an eyed merge on an eyeless root leave one face kept — the current merge's — not three.
    /// </remarks>
    [Test]
    public void ClearMergeMDLs_AfterEyedMergesWerePainted_KeepsNoFaceForThem()
    {
        PropModels.ModelFrames root = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: SyntheticSkinnedModel.WithBones("root"));
        PropModels.ModelFrames eyed = root with
        {
            Eyeballs = [new StudioEyeball(0, (10f, 0f, 0f), 0f, 0.5f, (0f, 0f, 1f), (1f, 0f, 0f), 1f)],
        };
        VguiMdlPanel panel = new(null, "model", new FramesCache(path => path.Contains("hat", StringComparison.Ordinal) ? eyed : root))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/demo.mdl");

        for (int round = 0; round < 3; round++)
        {
            panel.ClearMergeMDLs();
            panel.SetMergeMDL("models/player/items/demo/hat.mdl");
            panel.Paint(new RecordingModelSurface(), Context());
        }

        panel.KeptFaces.ShouldBe(1, "the current merge's face only");
        panel.ClearMergeMDLs();
        panel.KeptFaces.ShouldBe(0);
    }

    [Test]
    public void ApplySettings_ALightsBlock_IsParsedIntoTheSun()
    {
        VguiMdlPanel panel = new(null, "model", Cache.None);
        KeyValuesTree resource = Resource("""
            lights
            {
                "light1"
                {
                    "name" "directional"
                    "color" "0 1 0"
                    "direction" "0 0 1"
                }
            }
            """);

        panel.ApplySettings(resource, Context());

        panel.Sun!.Value.Green.ShouldBe(1f);
        panel.Sun.Value.DirectionZ.ShouldBe(1f);
    }

    [Test]
    public void Paint_NoModelName_EmitsNoPaint3DCall()
    {
        VguiMdlPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithOneBone()));
        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        surface.Draws.ShouldBeEmpty();
    }

    [Test]
    public void Paint_ARootModel_EmitsOneDrawCarryingItsPath()
    {
        VguiMdlPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithOneBone()))
        {
            Wide = 100,
            Tall = 50,
        };

        panel.SetMDL("models/player/scout.mdl");

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        surface.Draws.Count.ShouldBe(1);
        surface.Draws[0].Models.Count.ShouldBe(1);
        surface.Draws[0].Models[0].ModelPath.ShouldBe("models/player/scout.mdl");

        // `Paint3D`'s rectangle is the panel's own, panel-relative (`IVguiSurface.Paint3D`'s remarks).
        surface.Draws[0].Left.ShouldBe(0);
        surface.Draws[0].Top.ShouldBe(0);
        surface.Draws[0].Right.ShouldBe(100);
        surface.Draws[0].Bottom.ShouldBe(50);
    }

    [Test]
    public void Paint_ARootAndAMergeModel_EmitsBothInOneDraw()
    {
        // Two bones, one shared name ("root") and one not — `SyntheticSkinnedModel.WithBones`'s own note: a
        // fixture sharing every bone name cannot see a merge failure, so the weapon-shaped model here keeps
        // one bone the wearer does not have.
        VguiMdlPanel panel = new(
            null,
            "model",
            Cache.Of(path => path == "models/player/demo.mdl"
                ? SyntheticSkinnedModel.WithBones("root")
                : SyntheticSkinnedModel.WithBones("root", "muzzle")))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/demo.mdl");
        panel.SetMergeMDL("models/weapons/c_models/c_stickybomb_launcher.mdl");

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        surface.Draws.Count.ShouldBe(1);
        surface.Draws[0].Models.Count.ShouldBe(2);
        surface.Draws[0].Models[0].ModelPath.ShouldBe("models/player/demo.mdl");
        surface.Draws[0].Models[1].ModelPath.ShouldBe("models/weapons/c_models/c_stickybomb_launcher.mdl");
    }

    [Test]
    public void Paint_DefaultCameraState_MatchesThePotteryWheelPanelConstructor()
    {
        // No `.res` file has touched the pivot or offset: pivot identity (SetIdentityMatrix(m_CameraPivot),
        // potterywheelpanel.cpp:242), offset (100, 0, 0) (:248) — `UpdateCameraTransform` (:765-773) then puts the
        // camera at (100, 0, 0) facing the same way the identity pivot does, angles (0, 0, 0).
        VguiMdlPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithOneBone()))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/scout.mdl");

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        // Read back through the actual camera matrix rather than a settable property (there is none any more —
        // CameraOrigin/CameraAngles are COMPUTED, per the coordinator's finding that the previous code stored them
        // directly and skipped the pivot/offset arithmetic entirely). Index 14 always carries the projection's own
        // NearZ*FarZ/(NearZ-FarZ) constant (about -3) EVEN AT the true world origin — that term does not vanish —
        // but a camera 100 units out along its own forward axis (the identity pivot's forward is +X, the same axis
        // the offset is along) makes it substantially MORE negative on top of that; -50 comfortably separates the
        // two (measured: about -103 here, about -3 at the true origin).
        float[] camera = surface.Draws[0].Camera;

        camera[14].ShouldBeLessThan(
            -50f, "the camera never left the world origin, so the default 100-unit offset was not applied");
    }

    [Test]
    public void Paint_ForcePosition_PutsTheCameraAtTheWorldOriginAndTheModelAtModelOrigin()
    {
        // PerformLayout's force_pos branch (basemodel_panel.cpp:381-387): ResetCameraPivot(); SetCameraOffset(0,0,0);
        // SetCameraPositionAndAngles(vec3_origin, vec3_angle) puts the CAMERA at the origin, and
        // SetModelAnglesAndPosition(m_angPlayer, m_vecPlayerPos) moves the MODEL to what ParseModelResInfo cached —
        // the exact swap the coordinator's review flagged: the previous code did the opposite (moved the camera to
        // the model's angles/origin and drew the model at identity).
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithOneBone();

        VguiBaseModelPanel panel = new(null, "model", Cache.Of(_ => model))
        {
            ForcePosition = true,
            ModelOrigin = (500f, 0f, 0f),
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/scout.mdl");

        RecordingModelSurface surface = new();

        VguiLayout.SolveTraverse(panel, Context());
        panel.Paint(surface, Context());

        float[] camera = surface.Draws[0].Camera;

        // The camera's translation row's X and Y are zero: it never left the world origin. Index 14 is the
        // projection's own NearZ*FarZ/(NearZ-FarZ) constant (about -3) — present even at the true origin, so it is
        // close to that small constant rather than zero, and specifically NOT the far-more-negative value (about
        // -103) the default-camera test sees for a camera 100 units out along its forward axis.
        camera[12].ShouldBe(0f, 0.001f);
        camera[13].ShouldBe(0f, 0.001f);
        camera[14].ShouldBeGreaterThan(-50f);

        // The model's one bone sits at ModelOrigin now, not at the origin AngleMatrix3x4 would leave it at
        // without ForcePosition.
        float[] rootBone = surface.Draws[0].Models[0].Bones![0];

        rootBone[3].ShouldBe(500f, 0.001f);
    }

    [Test]
    public void Paint_NoForcePosition_LeavesTheModelAtTheOriginRegardlessOfModelOrigin()
    {
        // The common case: no stock TF2 HUD .res sets force_pos, so ModelOrigin/ModelAngles are cached but never
        // applied — the model draws wherever AnimatingEntity's own bind pose puts it (the origin, for one bone at
        // the rest position), and the CAMERA is what backs away instead.
        VguiBaseModelPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithOneBone()))
        {
            ModelOrigin = (500f, 0f, 0f),
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/scout.mdl");

        RecordingModelSurface surface = new();

        VguiLayout.SolveTraverse(panel, Context());
        panel.Paint(surface, Context());

        float[] rootBone = surface.Draws[0].Models[0].Bones![0];

        rootBone[3].ShouldBe(0f, 0.001f);
    }

    [Test]
    public void CycleAt_HalfASecondIntoAOneCyclePerSecondSequence_IsHalfACycle()
    {
        // AnimatedStudioBytes.OneSecondLoop: 31 frames at 30 fps is exactly one cycle a second
        // (Studio_CPS divides by numframes - 1 = 30). Half a second is half a cycle, which the sampler lands on frame 15
        // of 30 steps with no fraction left over.
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones("root") with
        {
            Models = [AnimatedStudioBytes.OneSecondLoop()],
        };

        VguiMdlPanel.CycleAt(model, sequence: 0, poseValues: [], cycleTime: 0.5d).ShouldBe(0.5f, 0.0001f);
    }

    [Test]
    public void CycleAt_TwoAndAHalfCyclesIntoALoopingSequence_WrapsToHalf()
    {
        // Same fixture, but far enough past one cycle that a non-looping sequence would already be held on its
        // last frame — this asserts the LOOPING path specifically wraps rather than holds.
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones("root") with
        {
            Models = [AnimatedStudioBytes.OneSecondLoop()],
            Groups = [(0, [new StudioSequence(
                // STUDIO_LOOPING, studio.h:3078 — StudioFlags is internal to Content.Assets and not visible here.
                Animation: 0, Flags: 0x0001, Label: "idle", Blend: null,
                Activity: "idle", ActivityWeight: 1)])],
        };

        // 2.5 cycles wraps to 0.5 of a cycle - the same cycle the half-second test landed on.
        VguiMdlPanel.CycleAt(model, sequence: 0, poseValues: [], cycleTime: 2.5d).ShouldBe(0.5f, 0.0001f);
    }

    [Test]
    public void Paint_AMergeModelSharingABoneName_TakesTheRootsBoneToWorldForThatBone()
    {
        // `CMDLPanel::OnPaint3D` (mdlpanel.cpp:493): `SetupBonesWithBoneMerge` folds the merge model's shared-named
        // bones from the root's already-built bone-to-world. `AnimatingEntity.Follows` is this project's version of
        // that (WeaponMergeContentTests already proves it for a real weapon/player pair); this checks the panel
        // actually wires it rather than merely holding both models unmerged.
        VguiMdlPanel panel = new(
            null,
            "model",
            Cache.Of(path => path == "models/player/demo.mdl"
                ? SyntheticSkinnedModel.WithBones("root")
                : SyntheticSkinnedModel.WithBones("root", "muzzle")))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/demo.mdl");
        panel.SetMergeMDL("models/weapons/c_models/c_stickybomb_launcher.mdl");

        // Move the ROOT away from the origin (m_RootMDL.m_MDLToWorld, mdlpanel.cpp:233-237). With both models left
        // at identity, an unmerged weapon bone also sits at the origin and equals the root's by coincidence, so the
        // comparison below could not fail — measured: removing `Follows` left this test green before this line.
        panel.SetModelAnglesAndPosition((0f, 0f, 0f), (500f, 0f, 0f));

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        float[] rootBone = surface.Draws[0].Models[0].Bones![0];
        float[] mergeBone = surface.Draws[0].Models[1].Bones![0];

        rootBone[3].ShouldBe(500f, 0.001f);
        mergeBone.ShouldBe(rootBone);
    }

    /// <summary>
    /// Each paint poses anew (B1367): `CMDL::SetUpBones` keeps nothing of the paint before, whether the sequence goes on or starts again (mdlpanel.cpp:547).
    /// The root and what is merged onto it stand where the panel has them now.
    /// </summary>
    [Test]
    public void Paint_Again_PosesAnew([Values] bool anew)
    {
        // One model each, as a cache has: a new one each time is posed anew for being new.
        PropModels.SkinnedModel root = SyntheticSkinnedModel.WithBones("root"), merged = SyntheticSkinnedModel.WithBones("root");
        VguiMdlPanel panel = new(null, "model", Cache.Of(path => path == "models/player/demo.mdl" ? root : merged)) { Wide = 100, Tall = 100 };

        panel.SetMDL("models/player/demo.mdl");
        panel.SetMergeMDL("models/weapons/c_models/c_toolbox.mdl");

        (Painted(500f, 10d), Painted(700f, 10.1d)).ShouldBe(((500f, 500f), (700f, 700f)));

        (float Root, float Merge) Painted(float at, double now)
        {
            panel.RealTimeSeconds = now;

            if (anew)
            {
                panel.SetSequence(0, resetSequence: true);
            }

            panel.SetModelAnglesAndPosition((0f, 0f, 0f), (at, 0f, 0f));
            RecordingModelSurface surface = new();
            panel.Paint(surface, Context());
            return (surface.Draws[0].Models[0].Bones![0][3], surface.Draws[0].Models[1].Bones![0][3]);
        }
    }

    [Test]
    public void Paint_ASkinAndBody_DrawTheModelsOwnSkinRowAndBodyNumber()
    {
        // CMDL::Draw with m_nSkin/m_nBody (mdlpanel.cpp:469, :499): a skin picks a row of the model's own skin table,
        // an out-of-range one falls back to row 0; each merge model carries its own (SetMergeMDL's nSkin, :845).
        IReadOnlyDictionary<int, int> red = new Dictionary<int, int> { [0] = 10 };
        IReadOnlyDictionary<int, int> blue = new Dictionary<int, int> { [0] = 11 };
        IReadOnlyList<(int Base, int Count)> parts = [(1, 2)];

        VguiMdlPanel panel = new(null, "model", new FramesCache(path => new PropModels.ModelFrames(
            [], new Dictionary<int, (int, int, float)>(), [], [],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            SkinSwaps: [red, blue],
            BodyParts: parts)))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/scout.mdl");
        panel.SetSkin(1);
        panel.SetBody(1);
        panel.SetMergeMDL("models/weapons/c_models/c_scattergun.mdl", skin: 7);

        RecordingModelSurface surface = new();

        panel.Paint(surface, Context());

        ModelInstance root = surface.Draws[0].Models[0];
        ModelInstance merge = surface.Draws[0].Models[1];

        (root.SkinSwap, root.Body, root.BodyParts).ShouldBe((blue, 1, parts));
        merge.SkinSwap.ShouldBe(red, "skin 7 is past the table's two rows, so row 0");
    }

    [Test]
    public void SetMergeMDL_WithNoRootModel_IsRefused()
    {
        // "Verify that we have a root model to merge to." (mdlpanel.cpp:835-837).
        VguiMdlPanel panel = new(null, "model", Cache.None);

        panel.SetMergeMDL("models/weapons/c_models/c_scattergun.mdl").ShouldBeNull();
        panel.MergeMdls.ShouldBeEmpty();
    }


    [Test]
    public void ParseModelResInfo_AModelBlock_ReadsNameSkinAnglesAndOrigin()
    {
        // basemodel_panel.cpp:88-99, defaults at :95-96.
        VguiBaseModelPanel panel = new(null, "model", Cache.None);
        KeyValuesTree modelBlock = Resource("""
            model
            {
                "modelname" "models/player/scout.mdl"
                "skin" "2"
                "angles_y" "90"
                "origin_x" "50"
                "spotlight" "1"
            }
            """).Find("model")!;

        panel.ParseModelResInfo(modelBlock);

        panel.ResModelName.ShouldBe("models/player/scout.mdl");
        panel.ResSkin.ShouldBe(2);
        panel.ModelName.ShouldBeNull("CBaseModelPanel stores m_pszModelName and never calls SetMDL with it");
        panel.ModelAngles.ShouldBe((0f, 90f, 0f));
        panel.ModelOrigin.ShouldBe((50f, 5f, 5f));
        panel.UseSpotlight.ShouldBeTrue();
    }

    [Test]
    public void ParseModelResInfo_NoOriginGiven_DefaultsTo110_5_5()
    {
        // basemodel_panel.cpp:95: `GetFloat( "origin_x", 110.0 )`, `"origin_y", 5.0`, `"origin_z", 5.0`.
        VguiBaseModelPanel panel = new(null, "model", Cache.None);
        KeyValuesTree modelBlock = Resource("""
            model
            {
                "modelname" "models/player/scout.mdl"
            }
            """).Find("model")!;

        panel.ParseModelResInfo(modelBlock);

        panel.ModelOrigin.ShouldBe((110f, 5f, 5f));
    }

    [Test]
    public void ApplySettings_AModelBlock_IsFoundAmongTheResourcesOtherKeys()
    {
        // `CBaseModelPanel::ApplySettings` (basemodel_panel.cpp:46-83) reads `fov` itself and then finds the
        // `model` sub-block by name among the resource's other keys.
        VguiBaseModelPanel panel = new(null, "model", Cache.None);
        KeyValuesTree resource = Resource("""
            xpos 0
            fov 45
            model
            {
                "modelname" "models/player/scout.mdl"
            }
            """);

        panel.ApplySettings(resource, Context());

        panel.FieldOfView.ShouldBe(45f);
        panel.ResModelName.ShouldBe("models/player/scout.mdl");
    }

    [Test]
    public void ApplySettings_AFractionalFov_Truncates()
    {
        // `inResourceData->GetInt( "fov", flFOV )` (basemodel_panel.cpp:56) is GetInt, not GetFloat — KeyValues'
        // GetInt does `atoi`, which truncates toward zero rather than rounding.
        VguiBaseModelPanel panel = new(null, "model", Cache.None);
        KeyValuesTree resource = Resource("fov 45.9");

        panel.ApplySettings(resource, Context());

        panel.FieldOfView.ShouldBe(45f);
    }

    [Test]
    public void ParseModelAnimInfo_TwoAnimationsOneDefault_RecordsBoth()
    {
        // basemodel_panel.cpp:122-134.
        VguiBaseModelPanel panel = new(null, "model", Cache.None);
        KeyValuesTree modelBlock = Resource("""
            model
            {
                "modelname" "models/player/scout.mdl"
                "animation"
                {
                    "name" "idle"
                    "sequence" "idle"
                    "default" "1"
                }
                "animation"
                {
                    "name" "taunt"
                    "sequence" "taunt"
                }
            }
            """).Find("model")!;

        panel.ParseModelResInfo(modelBlock);

        panel.Animations.Count.ShouldBe(2);
        panel.Animations[0].Name.ShouldBe("idle");
        panel.Animations[0].Default.ShouldBeTrue();
        panel.Animations[1].Name.ShouldBe("taunt");
        panel.Animations[1].Default.ShouldBeFalse();
    }

    [Test]
    public void ParseModelAttachInfo_AnAttachedModelBlock_RecordsNameAndSkin()
    {
        // basemodel_panel.cpp:148-159.
        VguiBaseModelPanel panel = new(null, "model", Cache.None);
        KeyValuesTree modelBlock = Resource("""
            model
            {
                "modelname" "models/player/scout.mdl"
                "attached_model"
                {
                    "modelname" "models/weapons/c_models/c_scattergun.mdl"
                    "skin" "1"
                }
            }
            """).Find("model")!;

        panel.ParseModelResInfo(modelBlock);

        panel.Attachments.Count.ShouldBe(1);
        panel.Attachments[0].ModelName.ShouldBe("models/weapons/c_models/c_scattergun.mdl");
        panel.Attachments[0].Skin.ShouldBe(1);
    }

    [Test]
    public void ParseModelAttachInfo_NoSkinGiven_DefaultsToMinusOne()
    {
        // basemodel_panel.cpp:158: `GetInt( "skin", -1 )`.
        VguiBaseModelPanel panel = new(null, "model", Cache.None);
        KeyValuesTree modelBlock = Resource("""
            model
            {
                "modelname" "models/player/scout.mdl"
                "attached_model" { "modelname" "models/weapons/c_models/c_scattergun.mdl" }
            }
            """).Find("model")!;

        panel.ParseModelResInfo(modelBlock);

        panel.Attachments[0].Skin.ShouldBe(-1);
    }

    [Test]
    public void ParseModelResInfo_TwoDefaultAnimations_UsesTheFirst()
    {
        // `FindDefaultAnim` (basemodel_panel.cpp:193-205) returns on the FIRST match; a later animation flagged
        // default too is never reached, so it never becomes the played sequence.
        VguiBaseModelPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithBones("root")));

        panel.SetMDL("models/player/scout.mdl");
        panel.RealTimeSeconds = 5d;

        panel.ParseModelResInfo(Resource("""
            model
            {
                "animation" { "name" "a" "sequence" "idle" "default" "1" }
                "animation" { "name" "b" "sequence" "idle" "default" "1" }
            }
            """).Find("model")!);

        // The default animation's SetSequence( iSequence, true ) moved the cycle start off SetMDL's zero.
        panel.CycleStartTime.ShouldBe(5d);
    }

    [Test]
    public void SetModelAnim_BySequenceLabel_PicksItAndResetsTheCycle()
    {
        // basemodel_panel.cpp:270-278: no activity named, so LookupSequence(sequence) — SkinnedModel.SequenceByLabel
        // here — and SetSequence(iSequence, true) resets m_flCycleStartTime to GetAutoPlayTime() (mdlpanel.cpp:547).
        VguiBaseModelPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithBones("root")));

        panel.SetMDL("models/player/scout.mdl");
        panel.RealTimeSeconds = 100d;
        panel.CycleStartTime = 1d;

        panel.SetModelAnim(new ModelPanelAnimation("idle", "idle", null, true));

        panel.Sequence.ShouldBe(0);
        panel.CycleStartTime.ShouldBe(100d);
    }

    [Test]
    public void SetModelAnim_ByActivity_ScansForAnExactMatchRatherThanAWeightedPick()
    {
        // FindSequenceFromActivity (basemodel_panel.cpp:229-244) is a plain linear scan for the first exact
        // activity-name match — this model has two sequences sharing "run" so a weighted selector could legally
        // answer either; the exact scan must answer the FIRST one, index 0.
        VguiBaseModelPanel panel = new(
            null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithActivities(("run_a", "run"), ("run_b", "run"))));

        panel.SetMDL("models/player/scout.mdl");
        panel.SetModelAnim(new ModelPanelAnimation("run", null, "run", true));

        panel.Sequence.ShouldBe(0);
    }

    [Test]
    public void SetMDL_OnABaseModelPanel_SetsMoveXToOneAndLeavesTheRestAtTheirDefaults()
    {
        // CBaseModelPanel::SetMDL (basemodel_panel.cpp:284-317) -> SetupModelAnimDefaults (:175):
        // SetPoseParameterByName( "move_x", 1.0f ) over CMDLPanel::SetMDL's Studio_CalcDefaultPoseParameters, which
        // sets every parameter to raw 0. move_x runs -1..1 so 1 normalises to 1; aim_yaw -180..180 so 0 is 0.5.
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones("root") with
        {
            PoseParameters = [new StudioPoseParameter("aim_yaw", -180f, 180f, 360f), new StudioPoseParameter("move_x", -1f, 1f, 0f)],
        };

        VguiBaseModelPanel panel = new(null, "model", Cache.Of(_ => model));

        panel.SetMDL("models/player/scout.mdl");

        panel.PoseParameters[0].ShouldBe(0.5f);
        panel.PoseParameters[1].ShouldBe(1f);
    }

    [Test]
    public void SetMDL_OnAPlainMdlPanel_LeavesMoveXAtItsDefault()
    {
        // move_x is CBaseModelPanel's (basemodel_panel.cpp:175), not CMDLPanel's.
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones("root") with
        {
            PoseParameters = [new StudioPoseParameter("move_x", -1f, 1f, 0f)],
        };

        VguiMdlPanel panel = new(null, "model", Cache.Of(_ => model));

        panel.SetMDL("models/player/scout.mdl");

        panel.PoseParameters[0].ShouldBe(0.5f);
    }

    [Test]
    public void Tick_AfterAnActiveSequenceExpires_RevertsToTheDefaultAnimation()
    {
        // CBaseModelPanel::OnTick (basemodel_panel.cpp:402-419): once GetAutoPlayTime() - m_flCycleStartTime passes
        // m_flActiveSequenceDuration, SetupModelDefaults runs again.
        VguiBaseModelPanel panel = new(null, "model", Cache.Of(_ => SyntheticSkinnedModel.WithBones("root")));

        panel.SetMDL("models/player/scout.mdl");
        panel.ParseModelResInfo(Resource("""
            model
            {
                "animation" { "name" "idle" "sequence" "idle" "default" "1" }
            }
            """).Find("model")!);

        panel.RealTimeSeconds = 0d;
        panel.PlaySequence("idle");
        panel.Sequence.ShouldBe(0);

        // One cycle of a one-bone, one-frame synthetic sequence has no meaningful fps, so the duration derived from
        // CyclesPerSecond is whatever the fixture's animation block gives it — the point under test is that ANY
        // elapsed time past it reverts, not the exact number of seconds.
        panel.RealTimeSeconds = 1_000_000d;
        panel.Tick();

        panel.CycleStartTime.ShouldBe(1_000_000d);
    }

    [Test]
    public void LookAtBounds_ALongThinBox_FitsTheTighterAxisNotABoundingSphere()
    {
        // A box 200 long (X) and 10 across (Y and Z) — a bounding SPHERE around it has radius sqrt(100^2+5^2+5^2)
        // ~= 100.25, and CPotteryWheelPanel::LookAt's own formula (radius / sin(halfFov)) would back a camera off
        // to ~141.7 units at a 90-degree fov. The real box fit instead reprojects all eight corners and finds the
        // TIGHTEST constraint, which for this box is the corner nearest the camera (X = -100, where the box's
        // narrow 5-unit half-width still has to clear the frame) - a materially smaller distance of exactly 105,
        // not a number a sphere approximation could produce.
        VguiBaseModelPanel panel = new(null, "model", Cache.None)
        {
            FieldOfView = 90f,
            Wide = 100,
            Tall = 100,
        };

        panel.LookAtBounds((-100f, -5f, -5f), (100f, 5f, 5f));

        panel.ModelOrigin.X.ShouldBe(105f, 0.01f);
        panel.ModelOrigin.Y.ShouldBe(0f, 0.01f);
        panel.ModelOrigin.Z.ShouldBe(0f, 0.01f);

        // Symmetric in Y and Z, so the reprojected screen bounds centre exactly on the panel and the camera needs
        // no centring nudge at all.
        panel.CameraOffset.X.ShouldBe(0f, 0.01f);
        panel.CameraOffset.Y.ShouldBe(0f, 0.01f);
        panel.CameraOffset.Z.ShouldBe(0f, 0.01f);
    }

    [Test]
    public void ApplyStartFramed_AModelWithAuthoredHullBounds_FitsTheCameraToThem()
    {
        // basemodel_panel.cpp:390-397: `start_framed` calls GetBoundingBox then LookAtBounds with whatever it
        // returns. Here that box comes from the model's own hull_min/hull_max header fields
        // (StudioLayout.HeaderHullMinOffset/MaxOffset), written directly into synthetic .mdl bytes — the same
        // long, thin box as the direct LookAtBounds test above, so the expected distance is the same 105.
        byte[] file = new byte[200];

        WriteVector3(file, 104, (-100f, -5f, -5f)); // hull_min
        WriteVector3(file, 116, (100f, 5f, 5f));    // hull_max

        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones("root") with { Models = [file] };

        // Wide/Tall come from a real HUD panel's own .res position/size keys, which this test does not exercise —
        // set directly, and before ApplySettings, so ApplyStartFramed sees the panel's real size the same way it
        // would after a real .res file's xpos/ypos/wide/tall keys had already been applied.
        VguiBaseModelPanel panel = new(null, "model", Cache.Of(_ => model))
        {
            Wide = 100,
            Tall = 100,
        };

        panel.SetMDL("models/player/scout.mdl");
        panel.ApplySettings(Resource("""
            fov 90
            start_framed 1
            """), Context());

        // `PerformLayout` (basemodel_panel.cpp:390-397) is where start_framed acts.
        VguiLayout.SolveTraverse(panel, Context());

        panel.ModelOrigin.X.ShouldBe(105f, 0.01f);
    }

    private static void WriteVector3(byte[] file, int offset, (float X, float Y, float Z) value)
    {
        BitConverter.GetBytes(value.X).CopyTo(file, offset);
        BitConverter.GetBytes(value.Y).CopyTo(file, offset + 4);
        BitConverter.GetBytes(value.Z).CopyTo(file, offset + 8);
    }

    /// <summary>Wraps a body in a root block, the way <c>Panel::ApplySettings</c>'s caller already has one.</summary>
    private static KeyValuesTree Resource(string body) =>
        KeyValuesTree.Load(Encoding.UTF8.GetBytes("Resource\n{\n" + body + "\n}"), "test.res", _ => null);

    internal static VguiContext Context()
    {
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);

        return new VguiContext(colours, VguiBorders.Load(scheme, colours, ScreenTall), scheme.Find("Fonts")!, 1920, ScreenTall, "english");
    }

    /// <summary>Every <see cref="IVguiSurface"/> member no-op except <see cref="IVguiSurface.Paint3D"/>, which records.</summary>
    internal sealed class RecordingModelSurface : IVguiSurface
    {
        public List<(int Left, int Top, int Right, int Bottom, float[] Camera, IReadOnlyList<ModelInstance> Models)> Draws { get; } = [];

        /// <summary>Each draw's particles, beside <see cref="Draws"/>.</summary>
        public List<IReadOnlyList<ParticleBatch>> Particles { get; } = [];

        public float AlphaMultiplier { get; set; } = 1f;

        public void PushMakeCurrent(VguiPanel panel, bool useInset)
        {
        }

        public void PopMakeCurrent(VguiPanel panel)
        {
        }

        public void Paint3D(
            int left, int top, int right, int bottom, float[] camera, IReadOnlyList<ModelInstance> models,
            IReadOnlyList<ParticleBatch>? particles = null)
        {
            Draws.Add((left, top, right, bottom, camera, models));
            Particles.Add([.. particles ?? []]);
        }

        public void DrawSetColor((byte Red, byte Green, byte Blue, byte Alpha) color)
        {
        }

        public void DrawFilledRect(int x0, int y0, int x1, int y1)
        {
        }

        public void DrawFilledRectFade(int x0, int y0, int x1, int y1, int alpha0, int alpha1, bool horizontal)
        {
        }

        public void DrawOutlinedRect(int x0, int y0, int x1, int y1)
        {
        }

        public void DrawSetTexture(string? texture)
        {
        }

        public void DrawTexturedQuad(float x0, float y0, float x1, float y1, float s0, float t0, float s1, float t1)
        {
        }

        public void DrawTexturedPolygon(System.ReadOnlySpan<VguiVertex> vertices)
        {
        }

        public void DrawTexturedRect(int x0, int y0, int x1, int y1)
        {
        }

        public void DrawTexturedSubRect(int x0, int y0, int x1, int y1, float s0, float t0, float s1, float t1)
        {
        }

        public (int Wide, int Tall) DrawGetTextureSize(string texture) => (0, 0);

        public void DrawSetTextFont(VguiFontAmalgam font)
        {
        }

        public void DrawSetTextColor((byte Red, byte Green, byte Blue, byte Alpha) color)
        {
        }

        public void DrawSetTextPos(int x, int y)
        {
        }

        public (int X, int Y) DrawGetTextPos() => (0, 0);

        public void DrawUnicodeChar(char character, VguiFontDrawType drawType = VguiFontDrawType.Default)
        {
        }

        public void DrawPrintText(string text, VguiFontDrawType drawType = VguiFontDrawType.Default)
        {
        }

        public int GetFontTall(VguiFontAmalgam font) => 0;

        public (int A, int B, int C) GetCharAbcWide(VguiFontAmalgam font, char character) => (0, 0, 0);

        public int GetCharacterWidth(VguiFontAmalgam font, char character) => 0;
    }

    /// <summary>An <see cref="IMdlCache"/> over synthetic skinned models, with no skins, parts or bodygroups.</summary>
    private sealed class Cache(Func<string, PropModels.SkinnedModel?> find) : IMdlCache
    {
        public static Cache None { get; } = new(_ => null);

        public static Cache Of(Func<string, PropModels.SkinnedModel?> find) => new(find);

        public PropModels.ModelFrames? FindMdl(string path) =>
            find(path) is { } model ? new PropModels.ModelFrames([], new Dictionary<int, (int, int, float)>(), [], [], Skinned: model) : null;

        public int FindBodygroup(string modelPath, string group) => -1;

        public int SetBodygroup(string modelPath, int group, int value, int body) => body;
    }

    /// <summary>One model for every path, found only once <see cref="LoadMdl"/> has loaded that path — and loadable only once <see cref="Available"/>.</summary>
    private sealed class LoadOnAskCache(PropModels.SkinnedModel model) : IMdlCache
    {
        public HashSet<string> Loaded { get; } = new(StringComparer.Ordinal);

        public bool Available { get; set; } = true;

        public PropModels.ModelFrames? FindMdl(string path) =>
            Loaded.Contains(path) ? new PropModels.ModelFrames([], new Dictionary<int, (int, int, float)>(), [], [], Skinned: model) : null;

        public PropModels.ModelFrames? LoadMdl(string path)
        {
            if (Available)
            {
                Loaded.Add(path);
            }

            return FindMdl(path);
        }

        public int FindBodygroup(string modelPath, string group) => -1;

        public int SetBodygroup(string modelPath, int group, int value, int body) => body;
    }

    /// <summary>An <see cref="IMdlCache"/> answering whole <see cref="PropModels.ModelFrames"/>, with its own render context target.</summary>
    private sealed class FramesCache(Func<string, PropModels.ModelFrames?> find) : IMdlCache
    {
        public StudioViewTarget ViewTarget { get; } = new();

        public PropModels.ModelFrames? FindMdl(string path) => find(path);

        public IReadOnlyList<int>? PackedOrder(string path) => PanelMeshFlexFixture.Order;

        public int FindBodygroup(string modelPath, string group) => -1;

        public int SetBodygroup(string modelPath, int group, int value, int body) => body;
    }
}
